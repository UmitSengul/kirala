using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kirala.Messaging.Outbox;

/// <summary>
/// D-P3b-3/6/7/D-P4-1: outbox satırlarını <c>occurred_at</c> sırasıyla yayınlar.
/// İş mantığı test edilebilir <see cref="RunOnceAsync"/>'te; <see cref="BackgroundService"/> yalnız döngüdür.
/// <c>published_at</c> yalnız publisher confirm sonrası, başarılan satırlar için tek update ile yazılır.
/// Dispatcher servise özgü EF bilmez: satırları <see cref="IOutboxSource"/> üzerinden okur/işaretler.
/// </summary>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    IOutboxTransport transport,
    IOptions<OutboxOptions> options,
    OutboxMetrics metrics,
    TimeProvider timeProvider,
    ILogger<OutboxDispatcher> logger,
    string? sourceKey = null) : BackgroundService
{
    /// <summary>Tek tur: en fazla <see cref="OutboxOptions.BatchSize"/> satır; ilk hatada tur biter (head-of-line).</summary>
    /// <returns>Onaylanan ve işaretlenen satır sayısı.</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        await using var scope = scopeFactory.CreateAsyncScope();
        // K3: tek host'ta modül başına publisher. Kaynak keyed ise yalnız o modülün outbox'ı okunur
        // (son kayıt kazanır hatası imkânsız); null ise eski tek-modül davranışı korunur.
        var source = sourceKey is null
            ? scope.ServiceProvider.GetRequiredService<IOutboxSource>()
            : scope.ServiceProvider.GetRequiredKeyedService<IOutboxSource>(sourceKey);

        var batch = await source.ReadBatchAsync(settings.BatchSize, cancellationToken);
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
                await RecordFailureAsync(source, message.Id, cancellationToken);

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

        // Onay sonrası işaretleme: yayınlananlar tek update'te yazılır (D-P3b-3).
        var publishedAt = timeProvider.GetUtcNow();
        await source.MarkPublishedAsync(
            published.Select(message => message.Id).ToArray(),
            publishedAt,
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
                // D-P3b-7: arka plan hatası host'u düşürmez; sonraki tur yeniden dener.
                failed = true;
                logger.LogError(exception, "outbox.dispatcher.round_failed");
            }

            try
            {
                var delay = failed && settings.FailureBackoffSeconds > 0
                    ? TimeSpan.FromSeconds(settings.FailureBackoffSeconds)
                    : TimeSpan.FromSeconds(settings.PollIntervalSeconds);

                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RecordFailureAsync(
        IOutboxSource source,
        Guid eventId,
        CancellationToken cancellationToken)
    {
        try
        {
            await source.RecordFailureAsync(eventId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Deneme sayacı yalnız teşhis içindir; kaydı yazamamak yayın turunu gizlemez.
            logger.LogWarning(exception, "outbox.failure.record_failed id={EventId}", eventId);
        }
    }
}
