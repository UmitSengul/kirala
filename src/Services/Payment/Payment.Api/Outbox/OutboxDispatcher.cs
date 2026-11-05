using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payment.Api.Data;
using Payment.Api.Payments;

namespace Payment.Api.Outbox;

/// <summary>
/// D-P5-7 (P3b deseni): outbox satırlarını <c>occurred_at</c> sırasıyla yayınlar.
/// İş mantığı test edilebilir <see cref="RunOnceAsync"/>'te; <see cref="BackgroundService"/> yalnız döngüdür.
/// <c>published_at</c> yalnız publisher confirm sonrası, başarılan satırlar için tek update ile yazılır.
/// </summary>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOutboxTransport transport,
    IOptions<OutboxOptions> options,
    OutboxMetrics metrics,
    TimeProvider timeProvider,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan PublishFailureBackoff = TimeSpan.FromSeconds(1);

    /// <summary>Tek tur: en fazla <see cref="OutboxOptions.BatchSize"/> satır; ilk hatada tur biter (head-of-line).</summary>
    /// <returns>Onaylanan ve işaretlenen satır sayısı.</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();

        var batch = await db.OutboxMessages
            .AsNoTracking()
            .Where(message => message.PublishedAt == null)
            .OrderBy(message => message.OccurredAt)
            .ThenBy(message => message.Id)
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        if (batch.Count == 0)
        {
            return 0;
        }

        var published = new List<OutboxMessage>(batch.Count);

        foreach (var message in batch)
        {
            try
            {
                await transport.PublishAsync(message.Type, message.Payload, cancellationToken);
            }
            catch (OutboxPublishException exception)
            {
                // Head-of-line: sonraki satırlar bu turda denenmez, sıra korunur.
                logger.LogWarning(
                    exception,
                    "outbox.publish.failed id={EventId} type={Type}; tur durduruldu",
                    message.Id,
                    message.Type);
                break;
            }

            published.Add(message);
            metrics.RecordPublished(message.Type);
        }

        if (published.Count == 0)
        {
            return 0;
        }

        // Onay sonrası işaretleme: yayınlananlar tek update'te yazılır.
        var publishedAt = timeProvider.GetUtcNow();
        var ids = published.Select(message => message.Id).ToArray();

        await db.OutboxMessages
            .Where(message => ids.Contains(message.Id) && message.PublishedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(message => message.PublishedAt, publishedAt),
                cancellationToken);

        return published.Count;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;

        if (!settings.Enabled)
        {
            logger.LogInformation("outbox.dispatcher.disabled");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var failed = false;

            try
            {
                var published = await RunOnceAsync(stoppingToken);
                if (published > 0)
                {
                    logger.LogInformation("outbox.published count={Count}", published);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // Arka plan hatası host'u düşürmez; sonraki tur yeniden dener.
                failed = true;
                logger.LogError(exception, "outbox.dispatcher.round_failed");
            }

            try
            {
                var delay = failed
                    ? PublishFailureBackoff
                    : TimeSpan.FromSeconds(settings.PollIntervalSeconds);

                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
