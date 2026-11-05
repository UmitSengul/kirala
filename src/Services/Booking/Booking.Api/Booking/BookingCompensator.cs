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
                if (outcome is VoidOutcome.Unavailable)
                {
                    failures.Add(new CompensationFailure("void_payment", "unavailable"));
                    logger.LogError("void_payment unavailable: booking={BookingId}", bookingId);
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
