using Booking.Api.Booking;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booking.Api.Reaper;

/// <summary>
/// D-P3b-4: süreç yarıda kaldığında geride kalan <c>PendingPayment</c> satırlarını toplar.
/// İş mantığı test edilebilir <see cref="RunOnceAsync"/>'te; <see cref="PendingBookingReaperService"/> yalnız döngüdür.
/// </summary>
public sealed class PendingBookingReaper(
    IServiceScopeFactory scopeFactory,
    IAvailabilityGateway availability,
    IPaymentGateway payments,
    IOptions<ReaperOptions> options,
    TimeProvider timeProvider,
    ILogger<PendingBookingReaper> logger)
{
    /// <summary>
    /// Tek tur: <c>status='PendingPayment' AND updated_at &lt; cutoff</c>, <c>created_at</c> sırasıyla en fazla
    /// <see cref="ReaperOptions.BatchSize"/> kayıt. Her kayıt için envanter bırakılır, sonra guard'lı tek
    /// transaction'da durum + <c>booking.cancelled</c> + outbox yazılır; guard 0 satır derse yan etki olmaz (AC-6).
    /// </summary>
    /// <returns>Bu turda <c>Cancelled</c>'a geçirilen kayıt sayısı.</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = timeProvider.GetUtcNow();

        // AC-5: tam sınırda (yaş == PendingTimeoutMinutes) kayıt dokunulmaz; yalnız daha eskiler toplanır.
        var cutoff = now.AddMinutes(-settings.PendingTimeoutMinutes);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        var storeLogger = scope.ServiceProvider.GetRequiredService<ILogger<BookingService>>();
        var store = new BookingSagaStore(db, storeLogger);
        var compensator = new BookingCompensator(db, availability, payments, timeProvider, storeLogger);

        var candidates = await db.Bookings
            .AsNoTracking()
            .Where(candidate => candidate.Status == BookingStatus.PendingPayment
                && candidate.UpdatedAt < cutoff)
            .OrderBy(candidate => candidate.CreatedAt)
            .ThenBy(candidate => candidate.Id)
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        var cancelled = 0;

        foreach (var booking in candidates)
        {
            // Envanter önce: NotFound hata değil (AC-7). HoldId null ise (tx1 ile dış çağrı arasında
            // çökme) bırakılacak kayıtlı hold yoktur; TTL zaten düşürür.
            var failures = new List<CompensationFailure>();

            if (booking.HoldId is { } holdId)
            {
                failures = await compensator.CancelReservationAsync(
                    booking.Id, holdId, CancellationReasons.PendingTimeout, cancellationToken);
            }

            // Guard: yalnız hâlâ PendingPayment ise geçiş yapılır; müşteri iptali kazandıysa 0 satır.
            var committed = await store.CommitCancellationAsync(
                booking,
                CancellationReasons.PendingTimeout,
                [BookingStatus.PendingPayment],
                now,
                TraceId.New(),
                cancellationToken);

            if (!committed)
            {
                logger.LogInformation(
                    "reaper.skip bookingId={BookingId} reason=lost_race",
                    booking.Id);
                continue;
            }

            cancelled++;
            logger.LogInformation("reaper.cancelled bookingId={BookingId}", booking.Id);

            // AC-7: NotFound telafi hatası değildir; gerçek hatalar (unavailable/exception) kaydedilir,
            // kayıt yine de kapatılmış kalır.
            if (failures.Count > 0)
            {
                await compensator.RecordCompensationFailuresAsync(booking, failures, cancellationToken);
            }
        }

        return cancelled;
    }
}
