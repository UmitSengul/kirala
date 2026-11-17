using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Booking;

/// <summary>
/// Saga telafisi (D-P3-4): ReleaseHold + Void idempotent çağrılır; hata yutulmaz, loglanır ve
/// <c>booking.compensation_failed</c> olayı yazılır (P3b reaper konusu).
/// </summary>
internal sealed class BookingCompensator(
    BookingDbContext db,
    IAvailabilityGateway availability,
    IPaymentGateway payments,
    TimeProvider timeProvider,
    ILogger<BookingService> logger)
{
    public async Task<List<CompensationFailure>> CompensateAsync(
        Guid bookingId,
        Guid? holdId,
        string? paymentReference,
        bool releaseHold,
        bool voidPayment,
        CancellationToken cancellationToken)
    {
        var failures = new List<CompensationFailure>();

        if (releaseHold && holdId is { } id)
        {
            try
            {
                var outcome = await availability.ReleaseHoldAsync(id, cancellationToken);
                if (outcome is ReleaseOutcome.Unavailable)
                {
                    failures.Add(new CompensationFailure("release_hold", "unavailable"));
                    logger.LogError("release_hold unavailable: booking={BookingId}", bookingId);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add(new CompensationFailure("release_hold", exception.GetType().Name));
                logger.LogError(exception, "release_hold hata verdi: booking={BookingId}", bookingId);
            }
        }

        if (voidPayment && paymentReference is { } reference)
        {
            try
            {
                var outcome = await payments.VoidAsync(reference, cancellationToken);

                // D-P5-5 rev 2: zaten Voided → Voided; 409 gerçek hatadır (captured/refunded).
                if (outcome is VoidOutcome.InvalidTransition or VoidOutcome.Unavailable)
                {
                    var detail = outcome is VoidOutcome.InvalidTransition
                        ? "invalid_transition"
                        : "unavailable";

                    failures.Add(new CompensationFailure("void_payment", detail));
                    logger.LogError(
                        "void_payment {Detail}: booking={BookingId}",
                        detail,
                        bookingId);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add(new CompensationFailure("void_payment", exception.GetType().Name));
                logger.LogError(exception, "void_payment hata verdi: booking={BookingId}", bookingId);
            }
        }

        return failures;
    }

    /// <summary>
    /// D-P5-2 capture hatası telafisi: yetki <c>Void</c>, onaylanmış hold <c>CancelReservation</c>
    /// ile bırakılır. Sıra sabittir: para yetkisi iptal edilmeden envanter açılmaz.
    /// </summary>
    public async Task<List<CompensationFailure>> CompensateCaptureFailureAsync(
        Guid bookingId,
        Guid holdId,
        string? paymentReference,
        CancellationToken cancellationToken)
    {
        var failures = await CompensateAsync(
            bookingId, holdId, paymentReference, releaseHold: false, voidPayment: true, cancellationToken);

        failures.AddRange(await CancelReservationAsync(
            bookingId, holdId, CancellationReasons.PaymentUnavailable, cancellationToken));

        return failures;
    }

    /// <summary>
    /// Capture başarılı olduktan sonra booking commit'i yarış kaybederse para açıkta kalmasın:
    /// tam iade + <c>CancelReservation</c>. İade anahtarı iptal yoluyla aynı deterministiktir.
    /// </summary>
    public async Task<List<CompensationFailure>> CompensateCapturedAsync(
        Guid bookingId,
        Guid holdId,
        string paymentReference,
        CancellationToken cancellationToken)
    {
        var failures = new List<CompensationFailure>();

        try
        {
            var refund = await payments.RefundAsync(
                paymentReference,
                PaymentIdempotency.Refund(bookingId).ToString(),
                cancellationToken);

            if (refund is not RefundOutcome.Refunded)
            {
                var detail = refund is RefundOutcome.InvalidTransition ? "invalid_transition" : "unavailable";
                failures.Add(new CompensationFailure("refund_payment", detail));
                logger.LogError(
                    "refund_payment {Detail}: booking={BookingId}",
                    detail,
                    bookingId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            failures.Add(new CompensationFailure("refund_payment", exception.GetType().Name));
            logger.LogError(exception, "refund_payment hata verdi: booking={BookingId}", bookingId);
        }

        failures.AddRange(await CancelReservationAsync(
            bookingId, holdId, CancellationReasons.CustomerCancelled, cancellationToken));

        return failures;
    }

    /// <summary>
    /// D-P3-13: iptal (müşteri veya reaper) için <c>CancelReservation</c> çağrılır. <c>NotFound</c> yan
    /// etkisizdir (zaten iptal/başka booking); <c>Unavailable</c> telafi hatası olarak kaydedilir.
    /// </summary>
    public async Task<List<CompensationFailure>> CancelReservationAsync(
        Guid bookingId,
        Guid holdId,
        string reason,
        CancellationToken cancellationToken)
    {
        var failures = new List<CompensationFailure>();

        try
        {
            var outcome = await availability.CancelReservationAsync(
                holdId, bookingId, reason, cancellationToken);

            if (outcome is CancelOutcome.Unavailable)
            {
                failures.Add(new CompensationFailure("cancel_reservation", "unavailable"));
                logger.LogError("cancel_reservation unavailable: booking={BookingId}", bookingId);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            failures.Add(new CompensationFailure("cancel_reservation", exception.GetType().Name));
            logger.LogError(exception, "cancel_reservation hata verdi: booking={BookingId}", bookingId);
        }

        return failures;
    }

    /// <summary>Müşteri iptalinde hold bırakılamazsa durum commit'inden sonra olay yazılır.</summary>
    public async Task RecordCompensationFailuresAsync(
        Booking booking,
        IReadOnlyList<CompensationFailure> failures,
        CancellationToken cancellationToken)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            var traceId = TraceId.New();

            foreach (var failure in failures)
            {
                var record = BookingEvents.CompensationFailed(booking, failure.Step, failure.Detail, traceId, now);
                db.BookingEvents.Add(new BookingEvent
                {
                    BookingId = booking.Id,
                    Type = record.Type,
                    Payload = record.Json,
                    OccurredAt = record.OccurredAt,
                });
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "compensation_failed olayı yazılamadı: booking={BookingId}", booking.Id);
        }
    }
}

internal sealed record CompensationFailure(string Step, string Detail);
