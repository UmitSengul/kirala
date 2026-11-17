using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Booking.Api.Reaper;

/// <summary>
/// P18 (D-P18-3): <see cref="RefundReaper.RunOnceAsync"/>'i periyodik çalıştıran döngü.
/// Arka plan hatası host'u düşürmez; loglanır ve sonraki tur yeniden dener.
/// </summary>
public sealed class RefundReaperService(
    RefundReaper reaper,
    IOptions<RefundReaperOptions> options,
    TimeProvider timeProvider,
    ILogger<RefundReaperService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            logger.LogInformation("refund.reaper.disabled");
            return;
        }

        var interval = TimeSpan.FromSeconds(settings.IntervalSeconds);
        using var timer = new PeriodicTimer(interval, timeProvider);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await reaper.RunOnceAsync(stoppingToken);
                if (processed > 0)
                {
                    logger.LogInformation("refund.reaper.round count={Count}", processed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // P3b deseni: arka plan hatası host'u düşürmez; sonraki tur yeniden dener.
                logger.LogError(exception, "refund.reaper.round_failed");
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
