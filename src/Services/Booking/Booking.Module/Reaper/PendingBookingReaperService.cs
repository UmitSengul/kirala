using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booking.Api.Reaper;

/// <summary>
/// D-P3b-4/6/7: <see cref="PendingBookingReaper.RunOnceAsync"/>'i periyodik çalıştıran döngü.
/// Arka plan hatası host'u düşürmez; loglanır ve sonraki tur yeniden dener.
/// </summary>
public sealed class PendingBookingReaperService(
    PendingBookingReaper reaper,
    IOptions<ReaperOptions> options,
    TimeProvider timeProvider,
    ILogger<PendingBookingReaperService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            logger.LogInformation("reaper.disabled");
            return;
        }

        var interval = TimeSpan.FromSeconds(settings.IntervalSeconds);
        using var timer = new PeriodicTimer(interval, timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var cancelled = await reaper.RunOnceAsync(stoppingToken);
                if (cancelled > 0)
                {
                    logger.LogInformation("reaper.round count={Count}", cancelled);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // D-P3b-7: arka plan hatası host'u düşürmez; sonraki tur yeniden dener.
                logger.LogError(exception, "reaper.round_failed");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
