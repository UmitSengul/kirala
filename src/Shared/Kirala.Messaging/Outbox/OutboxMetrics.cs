using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace Kirala.Messaging.Outbox;

/// <summary>
/// D-P3b-5/D-P4-1: outbox sağlığı ortak. <c>outbox.published_total</c> her onaylı yayında
/// <c>type</c> etiketiyle artar; <c>outbox.pending_age_seconds</c> koleksiyon anında
/// <see cref="IOutboxSource"/> üzerinden en eski bekleyen satırın yaşını okur.
/// Meter adı servise özgüdür (<c>Kirala.Booking</c>, <c>Kirala.Payment</c>, <c>Kirala.Catalog</c>).
/// </summary>
public class OutboxMetrics
{
    public const string PublishedTotalName = "outbox.published_total";
    public const string PendingAgeSecondsName = "outbox.pending_age_seconds";
    public const string TypeTag = "type";

    private readonly Counter<long> _publishedTotal;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly string? _sourceKey;

    public OutboxMetrics(
        IMeterFactory meterFactory,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        string meterName,
        string? sourceKey = null)
    {
        _sourceKey = sourceKey;
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;

        var meter = meterFactory.Create(meterName);
        _publishedTotal = meter.CreateCounter<long>(
            PublishedTotalName,
            unit: "{message}",
            description: "Broker tarafından onaylanan outbox yayın sayısı.");
        meter.CreateObservableGauge(
            PendingAgeSecondsName,
            ObservePendingAge,
            unit: "s",
            description: "Yayınlanmayı bekleyen en eski outbox satırının yaşı.");
    }

    public void RecordPublished(string type)
        => _publishedTotal.Add(1, new KeyValuePair<string, object?>(TypeTag, type));

    private double ObservePendingAge()
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var source = _sourceKey is null
                ? scope.ServiceProvider.GetRequiredService<IOutboxSource>()
                : scope.ServiceProvider.GetRequiredKeyedService<IOutboxSource>(_sourceKey);

            // ObservableGauge senkron bir geri çağrıdır; EF/Npgsql async hattı sync-context
            // yakalamadığı için burada beklemek güvenlidir. Sorgu en eski satırı döndürür.
            var oldest = source.ReadBatchAsync(1, CancellationToken.None).GetAwaiter().GetResult();
            if (oldest.Count == 0)
            {
                return 0;
            }

            var age = (_timeProvider.GetUtcNow() - oldest[0].OccurredAt).TotalSeconds;
            return age > 0 ? age : 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Metrik toplama DB hatasıyla patlamamalı; tur zaten hatayı loglar.
            return 0;
        }
    }
}
