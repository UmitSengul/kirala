using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Booking;

/// <summary>
/// Booking servis yüzeyi: oluşturma saga'sına delege eder; sahiplikli GET ve iptal kurallarını uygular.
/// HTTP yüzeyi yoktur; A2 bu servisi çağırır.
/// </summary>
public sealed class BookingService(
    BookingDbContext db,
    TimeProvider timeProvider,
    ICatalogClient catalog,
    IAvailabilityGateway availability,
    IPaymentGateway payments,
    ILogger<BookingService> logger)
{
    private readonly BookingSagaStore _store = new(db, logger);
    private readonly BookingCompensator _compensator = new(db, availability, payments, timeProvider, logger);
    private readonly BookingCreateSaga _createSaga = new(
        db, timeProvider, catalog, availability, payments, logger);

    public Task<Result<BookingCreation>> CreateAsync(
        CreateBookingRequest request,
        CancellationToken cancellationToken = default)
        => _createSaga.CreateAsync(request, cancellationToken);

    /// <summary>
    /// D-P14-1: müşterinin rezervasyonları yeniden eskiye; eşit <c>CreatedAt</c>'te <c>Id</c> azalan
    /// ikincil sıra ile deterministik. <c>AsNoTracking</c>; yalnız liste okuması.
    /// </summary>
    public async Task<IReadOnlyList<Booking>> ListAsync(
        Guid customerId,
        int limit,
        CancellationToken cancellationToken = default)
        => await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.CustomerId == customerId)
            .OrderByDescending(booking => booking.CreatedAt)
            .ThenByDescending(booking => booking.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    /// <summary>Yalnız müşterinin kendi kaydı; başkasınınki <c>booking.not_found</c> (AC-9).</summary>
    public async Task<Result<Booking>> GetAsync(
        Guid bookingId,
        Guid customerId,
        CancellationToken cancellationToken = default)
    {
        var booking = await _store.FindByIdAsync(bookingId, customerId, cancellationToken);

        return booking is null
            ? Result<Booking>.Failure(BookingErrors.BookingNotFound)
            : Result<Booking>.Success(booking);
    }

    /// <summary>İptal: terminal kayıt yan etkisiz; başlamış rezervasyon iptal edilemez (AC-8, AC-16).</summary>
    public async Task<Result<Booking>> CancelAsync(
        Guid bookingId,
        Guid customerId,
        CancellationToken cancellationToken = default)
    {
        var booking = await _store.FindByIdAsync(bookingId, customerId, cancellationToken);

        if (booking is null)
        {
            return Result<Booking>.Failure(BookingErrors.BookingNotFound);
        }

        if (booking.Status == BookingStatus.Cancelled)
        {
            return Result<Booking>.Success(booking);
        }

        if (!booking.CanTransitionTo(BookingStatus.Cancelled))
        {
            return Result<Booking>.Failure(BookingErrors.InvalidTransition);
        }

        var now = timeProvider.GetUtcNow();

        // AC-16: yalnız henüz başlamamış rezervasyon iptal edilebilir; hold bırakılmaz.
        if (booking.PeriodStart <= now)
        {
            return Result<Booking>.Failure(BookingErrors.CancelWindowClosed);
        }

        // Commit booking'i Cancelled yapar; iade kararı için önceki durumu sakla.
        var wasConfirmed = booking.Status == BookingStatus.Confirmed;
        var paymentReference = booking.PaymentReference;

        // P18 (D-P18-1/5): iade niyeti iptal transaction'ına girer; anahtar iptal başına tek üretim.
        var refundRequest = wasConfirmed && !string.IsNullOrWhiteSpace(paymentReference)
            ? RefundRequest.Pending(booking, paymentReference, now)
            : null;

        var traceId = TraceId.New();
        var committed = await _store.CommitCancellationAsync(
            booking,
            CancellationReasons.CustomerCancelled,
            [BookingStatus.PendingPayment, BookingStatus.Confirmed],
            now,
            traceId,
            cancellationToken,
            refundRequest);

        if (!committed)
        {
            var current = await _store.FindByIdAsync(bookingId, customerId, cancellationToken);

            return current is null
                ? Result<Booking>.Failure(BookingErrors.BookingNotFound)
                : current.Status == BookingStatus.Cancelled
                    ? Result<Booking>.Success(current)
                    : Result<Booking>.Failure(BookingErrors.InvalidTransition);
        }

        var failures = new List<CompensationFailure>();
        var refundFailed = false;

        // P5-B + P18 (D-P18-2): onaylı rezervasyonda iade commit sonrası hemen denenir; mutlu yolda
        // ekstra tur yoktur. Başarısızlıkta satır pending kalır ve reaper aynı anahtarla toplar.
        if (refundRequest is not null)
        {
            logger.LogInformation(
                "refund.enqueued booking={BookingId} refund={RefundRequestId} amount={Amount} currency={Currency}",
                bookingId,
                refundRequest.Id,
                refundRequest.Amount,
                refundRequest.Currency);

            var refund = await RefundAsync(
                paymentReference!,
                refundRequest.IdempotencyKey,
                cancellationToken);
            var errorCode = refund is RefundOutcome.Refunded ? null : RefundErrorCode(refund);
            var markedAt = timeProvider.GetUtcNow();

            try
            {
                if (errorCode is null)
                {
                    await _store.MarkRefundDoneAsync(refundRequest.Id, markedAt, cancellationToken);
                }
                else
                {
                    await _store.MarkRefundPendingAsync(
                        refundRequest.Id, errorCode, markedAt, cancellationToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Commit sonrası kuyruk güncellemesi düşse bile satır pending kalır; reaper toplar.
                logger.LogError(
                    exception,
                    "refund.queue_update_failed booking={BookingId} refund={RefundRequestId}",
                    bookingId,
                    refundRequest.Id);
            }

            if (errorCode is not null)
            {
                refundFailed = true;
                failures.Add(new CompensationFailure("refund_payment", errorCode));
                logger.LogError(
                    "refund_payment {Detail}: booking={BookingId}",
                    errorCode,
                    bookingId);
                logger.LogWarning(
                    "refund.retry booking={BookingId} refund={RefundRequestId} error={Error}",
                    bookingId,
                    refundRequest.Id,
                    errorCode);
            }
            else
            {
                logger.LogInformation(
                    "refund.completed booking={BookingId} refund={RefundRequestId}",
                    bookingId,
                    refundRequest.Id);
            }
        }

        // Rezervasyon iptali durum commit'inden sonra; hata yutulmaz (D-P3-4, D-P3-13).
        if (booking.HoldId is { } holdId)
        {
            failures.AddRange(await _compensator.CancelReservationAsync(
                booking.Id, holdId, CancellationReasons.CustomerCancelled, cancellationToken));
        }

        if (failures.Count > 0)
        {
            await _compensator.RecordCompensationFailuresAsync(booking, failures, cancellationToken);
        }

        return refundFailed
            ? Result<Booking>.Failure(BookingErrors.PaymentRefundFailed)
            : Result<Booking>.Success(booking);
    }

    private async Task<RefundOutcome> RefundAsync(
        string paymentReference,
        Guid idempotencyKey,
        CancellationToken cancellationToken)
    {
        try
        {
            return await payments.RefundAsync(
                paymentReference,
                idempotencyKey.ToString(),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Refund hata verdi: payment={PaymentReference}", paymentReference);
            return new RefundOutcome.Unavailable();
        }
    }

    private static string RefundErrorCode(RefundOutcome refund) => refund switch
    {
        RefundOutcome.InvalidTransition => "invalid_transition",
        RefundOutcome.AlreadyRefunded => "invalid_transition",
        _ => "unavailable",
    };
}
