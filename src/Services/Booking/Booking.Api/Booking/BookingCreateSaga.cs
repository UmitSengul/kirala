using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Booking;

/// <summary>
/// Create saga'sı (D-P3-4/D-P3-5): tx1 → catalog/hold/authorize/confirm → tx2 + telafi.
/// <c>BookingService</c> yalnız HTTP'ye yakın yüzeyi tutar; bu sınıf akışın kendisidir.
/// </summary>
internal sealed class BookingCreateSaga(
    BookingDbContext db,
    TimeProvider timeProvider,
    ICatalogClient catalog,
    IAvailabilityGateway availability,
    IPaymentGateway payments,
    ILogger<BookingService> logger)
{
    private const int MaxDurationDays = 90;

    private readonly BookingSagaStore _store = new(db, logger);
    private readonly BookingCompensator _compensator = new(db, availability, payments, timeProvider, logger);

    public async Task<Result<BookingCreation>> CreateAsync(
        CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        var market = request.Market.Trim().ToUpperInvariant();
        var requestHash = RequestHash.Compute(request.ItemId, request.Start, request.End, market);

        // Idempotency önce: aynı anahtar + aynı gövde, süre geçmiş olsa bile mevcut kaydı döner (D-P3-6).
        var existing = await _store.FindExistingAsync(request.CustomerId, request.IdempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return _store.Replay(existing, requestHash);
        }

        if (!TryValidatePeriod(request.Start, request.End, out var periodError))
        {
            return Result<BookingCreation>.Failure(periodError);
        }

        CatalogItem? item;
        try
        {
            item = await catalog.GetItemAsync(request.ItemId, market, cancellationToken);
        }
        catch (CatalogUnavailableException exception)
        {
            logger.LogWarning(exception, "catalog.unavailable item={ItemId} market={Market}", request.ItemId, market);
            return Result<BookingCreation>.Failure(BookingErrors.CatalogUnavailable);
        }

        if (item is null)
        {
            return Result<BookingCreation>.Failure(BookingErrors.ItemNotFound);
        }

        var now = timeProvider.GetUtcNow();
        var traceId = TraceId.New();
        var start = request.Start.ToUniversalTime();
        var end = request.End.ToUniversalTime();
        var days = Pricing.Days(start, end);

        var booking = new Booking
        {
            Id = Guid.NewGuid(),
            CustomerId = request.CustomerId,
            ItemId = item.Id,
            VendorId = item.VendorId,
            Market = market,
            Currency = item.Price.Currency,
            DailyAmount = item.Price.Amount,
            Days = days,
            TotalAmount = Pricing.Total(item.Price.Amount, days),
            PeriodStart = start,
            PeriodEnd = end,
            Status = BookingStatus.PendingPayment,
            IdempotencyKey = request.IdempotencyKey,
            RequestHash = requestHash,
            CreatedAt = now,
            UpdatedAt = now,
        };

        // D-P3-5 tx1: satır + booking.created; süreç burada çökerse PendingPayment reaper'a kalır.
        var racedResult = await _store.TryInsertAsync(booking, traceId, now, cancellationToken);
        if (racedResult is not null)
        {
            return racedResult.Value;
        }

        HoldOutcome hold;
        try
        {
            hold = await availability.CreateHoldAsync(
                booking.ItemId,
                booking.PeriodStart,
                booking.PeriodEnd,
                booking.CustomerId,
                $"booking:{booking.Id}",
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "CreateHold hata verdi: booking={BookingId}", booking.Id);
            await _store.AbortPendingAsync(booking, "availability_unavailable", cancellationToken);
            return Result<BookingCreation>.Failure(BookingErrors.AvailabilityUnavailable);
        }

        // AC-5: hold alınamadıysa hiçbir şey satılmadı; tx1 satırı telafi ile silinir (D-P3-5).
        if (hold is not HoldOutcome.Created createdHold)
        {
            var (logReason, error) = hold switch
            {
                HoldOutcome.AlreadyExists => ("availability_conflict", BookingErrors.AvailabilityConflict),
                HoldOutcome.InvalidPeriod => ("period.invalid", BookingErrors.PeriodInvalid),
                HoldOutcome.Unavailable => ("availability_unavailable", BookingErrors.AvailabilityUnavailable),
                _ => throw new InvalidOperationException($"Bilinmeyen HoldOutcome: {hold.GetType().Name}"),
            };

            await _store.AbortPendingAsync(booking, logReason, cancellationToken);
            return Result<BookingCreation>.Failure(error);
        }

        var holdId = createdHold.HoldId;
        var payment = await AuthorizeAsync(booking, cancellationToken);

        if (payment is PaymentOutcome.Declined declined)
        {
            logger.LogInformation("payment.declined booking={BookingId} code={Code}", booking.Id, declined.Code);

            var failures = await _compensator.CompensateAsync(
                booking.Id, holdId, null, releaseHold: true, voidPayment: false, cancellationToken);

            var committed = await _store.CommitTransitionAsync(
                booking, BookingStatus.Cancelled, CancellationReasons.PaymentDeclined,
                holdId, null, failures, now, traceId, cancellationToken);

            if (!committed)
            {
                await _compensator.CompensateAsync(
                    booking.Id, holdId, null, releaseHold: true, voidPayment: false, cancellationToken);
            }

            return Result<BookingCreation>.Failure(BookingErrors.PaymentDeclined);
        }

        if (payment is not PaymentOutcome.Authorized authorized)
        {
            var failures = await _compensator.CompensateAsync(
                booking.Id, holdId, null, releaseHold: true, voidPayment: false, cancellationToken);

            var committed = await _store.CommitTransitionAsync(
                booking, BookingStatus.Cancelled, CancellationReasons.PaymentUnavailable,
                holdId, null, failures, now, traceId, cancellationToken);

            if (!committed)
            {
                await _compensator.CompensateAsync(
                    booking.Id, holdId, null, releaseHold: true, voidPayment: false, cancellationToken);
            }

            return Result<BookingCreation>.Failure(BookingErrors.PaymentUnavailable);
        }

        var confirmation = await ConfirmAsync(holdId, booking, cancellationToken);

        if (confirmation is ConfirmOutcome.Confirmed)
        {
            // D-P5-2: CreateHold → Authorize → ConfirmHold → Capture. Capture durumla idempotenttir;
            // anahtar rastgele olabilir (P5-B/5b).
            var capture = await CaptureAsync(
                booking, authorized.Reference, Guid.NewGuid().ToString(), cancellationToken);

            if (capture is CaptureOutcome.Captured)
            {
                var committed = await _store.CommitTransitionAsync(
                    booking, BookingStatus.Confirmed, null, holdId, authorized.Reference,
                    [], now, traceId, cancellationToken);

                if (!committed)
                {
                    // Yarışı başka yol kazandı; capture edilmiş para açıkta kalmasın.
                    var compensationFailures = await _compensator.CompensateCapturedAsync(
                        booking.Id, holdId, authorized.Reference, cancellationToken);

                    await _compensator.RecordCompensationFailuresAsync(
                        booking, compensationFailures, cancellationToken);

                    return Result<BookingCreation>.Failure(BookingErrors.InvalidTransition);
                }

                return Result<BookingCreation>.Success(new BookingCreation(booking, Replayed: false));
            }

            // AC-14: capture başarısız → yetkiyi iptal et, hold'u bırak, booking'i iptal et.
            // Müşteriye "ödeme tamamlanmadı" döner (paket kararı: reason=payment_unavailable).
            logger.LogWarning(
                "payment.capture_failed booking={BookingId} outcome={Outcome}",
                booking.Id,
                capture.GetType().Name);

            var failures = await _compensator.CompensateCaptureFailureAsync(
                booking.Id, holdId, authorized.Reference, cancellationToken);

            await _store.CommitTransitionAsync(
                booking, BookingStatus.Cancelled, CancellationReasons.PaymentUnavailable,
                holdId, authorized.Reference, failures, now, traceId, cancellationToken);

            return Result<BookingCreation>.Failure(BookingErrors.PaymentUnavailable);
        }

        if (confirmation is ConfirmOutcome.HoldNotFound)
        {
            // TTL doldu: hold geri alınamaz, yalnız ödeme yetkisi iptal edilir (D-P3-4).
            var failures = await _compensator.CompensateAsync(
                booking.Id, holdId, authorized.Reference, releaseHold: false, voidPayment: true, cancellationToken);

            await _store.CommitTransitionAsync(
                booking, BookingStatus.Cancelled, CancellationReasons.HoldExpired,
                holdId, authorized.Reference, failures, now, traceId, cancellationToken);

            return Result<BookingCreation>.Failure(BookingErrors.HoldExpired);
        }

        {
            var failures = await _compensator.CompensateAsync(
                booking.Id, holdId, authorized.Reference, releaseHold: true, voidPayment: true, cancellationToken);

            await _store.CommitTransitionAsync(
                booking, BookingStatus.Cancelled, CancellationReasons.ConfirmFailed,
                holdId, authorized.Reference, failures, now, traceId, cancellationToken);

            return Result<BookingCreation>.Failure(BookingErrors.AvailabilityUnavailable);
        }
    }

    private async Task<PaymentOutcome> AuthorizeAsync(Booking booking, CancellationToken cancellationToken)
    {
        try
        {
            return await payments.AuthorizeAsync(
                booking.Id,
                booking.CustomerId,
                new Money(booking.TotalAmount, booking.Currency),
                PaymentIdempotency.Authorize(booking.Id).ToString(),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Authorize hata verdi: booking={BookingId}", booking.Id);
            return new PaymentOutcome.Unavailable();
        }
    }

    private async Task<CaptureOutcome> CaptureAsync(
        Booking booking,
        string paymentReference,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        try
        {
            return await payments.CaptureAsync(paymentReference, idempotencyKey, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Capture hata verdi: booking={BookingId}", booking.Id);
            return new CaptureOutcome.Unavailable();
        }
    }

    private async Task<ConfirmOutcome> ConfirmAsync(
        Guid holdId,
        Booking booking,
        CancellationToken cancellationToken)
    {
        try
        {
            return await availability.ConfirmHoldAsync(holdId, booking.Id, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "ConfirmHold hata verdi: booking={BookingId}", booking.Id);
            return new ConfirmOutcome.Unavailable();
        }
    }

    private bool TryValidatePeriod(DateTimeOffset start, DateTimeOffset end, out string error)
    {
        error = string.Empty;

        if (end <= start)
        {
            error = BookingErrors.PeriodInvalid;
            return false;
        }

        if (end - start > TimeSpan.FromDays(MaxDurationDays))
        {
            error = BookingErrors.PeriodInvalid;
            return false;
        }

        if (start < timeProvider.GetUtcNow())
        {
            error = BookingErrors.PeriodInPast;
            return false;
        }

        return true;
    }
}
