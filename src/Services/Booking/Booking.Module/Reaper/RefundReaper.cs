using Booking.Api.Booking;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booking.Api.Reaper;

/// <summary>
/// P18 (D-P18-3/4/5/6): <c>refund_requests</c> içindeki <c>pending</c> ve zamanı gelmiş satırları
/// Payment'a aynı <c>Idempotency-Key</c> ile yeniden dener. İş mantığı test edilebilir
/// <see cref="RunOnceAsync"/>'te; <see cref="RefundReaperService"/> yalnız döngüdür.
/// </summary>
public sealed class RefundReaper(
    IServiceScopeFactory scopeFactory,
    IPaymentGateway payments,
    IOptions<RefundReaperOptions> options,
    TimeProvider timeProvider,
    ILogger<RefundReaper> logger)
{
    /// <summary>
    /// Tek tur: <c>status='pending' AND next_attempt_at &lt;= now</c>, <c>next_attempt_at</c>/<c>created_at</c>
    /// sırasıyla en fazla <see cref="RefundReaperOptions.BatchSize"/> satır. Her satır koşullu
    /// <c>UPDATE ... WHERE id=@id AND status='pending'</c> ile sahiplenilir; kaybeden tur atlar.
    /// </summary>
    /// <returns>Bu turda Payment'a denenmiş (done veya retry/failed) satır sayısı.</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow();

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();

        var candidates = await db.RefundRequests
            .AsNoTracking()
            .Where(candidate => candidate.Status == RefundRequestStatus.Pending
                && candidate.NextAttemptAt <= now)
            .OrderBy(candidate => candidate.NextAttemptAt)
            .ThenBy(candidate => candidate.CreatedAt)
            .ThenBy(candidate => candidate.Id)
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        var processed = 0;

        foreach (var refund in candidates)
        {
            // Koşullu sahiplenme (D-P18-5): aynı satırı başka tur/instance bitirdiyse 0 satır.
            var claimed = await db.RefundRequests
                .Where(candidate => candidate.Id == refund.Id
                    && candidate.Status == RefundRequestStatus.Pending
                    && candidate.NextAttemptAt <= now)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(candidate => candidate.UpdatedAt, now),
                    cancellationToken);

            if (claimed == 0)
            {
                logger.LogInformation(
                    "refund.skip booking={BookingId} refund={RefundRequestId} reason=lost_race",
                    refund.BookingId,
                    refund.Id);
                continue;
            }

            var outcome = await RefundAsync(refund, cancellationToken);
            processed++;

            if (outcome is RefundOutcome.Refunded or RefundOutcome.AlreadyRefunded)
            {
                var completed = await db.RefundRequests
                    .Where(candidate => candidate.Id == refund.Id
                        && candidate.Status == RefundRequestStatus.Pending)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(candidate => candidate.Status, RefundRequestStatus.Done)
                            .SetProperty(candidate => candidate.LastError, (string?)null)
                            .SetProperty(candidate => candidate.UpdatedAt, now),
                        cancellationToken);

                if (completed > 0)
                {
                    logger.LogInformation(
                        "refund.completed booking={BookingId} refund={RefundRequestId} attempts={Attempts} via={Via}",
                        refund.BookingId,
                        refund.Id,
                        refund.Attempts,
                        outcome is RefundOutcome.AlreadyRefunded ? "invalid_transition" : "refund");
                }

                continue;
            }

            await RecordFailureAsync(db, refund, outcome, settings, now, cancellationToken);
        }

        return processed;
    }

    private async Task<RefundOutcome> RefundAsync(
        RefundRequest refund,
        CancellationToken cancellationToken)
    {
        try
        {
            // Tutar gönderilmez → kalan bakiye (P17); anahtar satırdaki anahtardır (D-P18-5).
            return await payments.RefundAsync(
                refund.PaymentReference,
                refund.IdempotencyKey.ToString(),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "refund.payment_exception booking={BookingId} refund={RefundRequestId}",
                refund.BookingId,
                refund.Id);
            return new RefundOutcome.Unavailable();
        }
    }

    private async Task RecordFailureAsync(
        BookingDbContext db,
        RefundRequest refund,
        RefundOutcome outcome,
        RefundReaperOptions settings,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var attempts = refund.Attempts + 1;
        var exhausted = attempts >= settings.MaxAttempts;
        var error = outcome is RefundOutcome.InvalidTransition ? "invalid_transition" : "unavailable";
        var nextAttemptAt = exhausted ? now : now.Add(Backoff(attempts, settings));

        var updated = await db.RefundRequests
            .Where(candidate => candidate.Id == refund.Id
                && candidate.Status == RefundRequestStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Attempts, attempts)
                    .SetProperty(candidate => candidate.LastError, error)
                    .SetProperty(
                        candidate => candidate.Status,
                        exhausted ? RefundRequestStatus.Failed : RefundRequestStatus.Pending)
                    .SetProperty(candidate => candidate.NextAttemptAt, nextAttemptAt)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

        if (updated == 0)
        {
            logger.LogInformation(
                "refund.skip booking={BookingId} refund={RefundRequestId} reason=lost_race",
                refund.BookingId,
                refund.Id);
            return;
        }

        if (exhausted)
        {
            logger.LogWarning(
                "refund.queue_exhausted booking={BookingId} refund={RefundRequestId} attempts={Attempts} error={Error}",
                refund.BookingId,
                refund.Id,
                attempts,
                error);
            return;
        }

        logger.LogWarning(
            "refund.retry booking={BookingId} refund={RefundRequestId} attempts={Attempts} error={Error} next={NextAttemptAt}",
            refund.BookingId,
            refund.Id,
            attempts,
            error,
            nextAttemptAt);
    }

    /// <summary>D-P18-4: <c>min(2^attempts × base, cap)</c> saniye; <c>attempts</c> artırılmış değerdir.</summary>
    internal static TimeSpan Backoff(int attempts, RefundReaperOptions settings)
    {
        var seconds = Math.Min(
            Math.Pow(2, attempts) * settings.BaseDelaySeconds,
            settings.MaxDelaySeconds);

        return TimeSpan.FromSeconds(seconds);
    }
}
