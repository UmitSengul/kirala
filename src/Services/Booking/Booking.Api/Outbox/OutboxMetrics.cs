using System.Diagnostics.Metrics;
using Booking.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Api.Outbox;

/// <summary>
/// D-P3b-5: outbox sağlığı. <c>outbox.published_total</c> her onaylı yayında <c>type</c> etiketiyle artar;
/// <c>outbox.pending_age_seconds</c> koleksiyon anında DB'den en eski bekleyen satırın yaşını okur.
/// </summary>
public sealed class OutboxMetrics
{
    public const string MeterName = "Kirala.Booking";
    public const string PublishedTotalName = "outbox.published_total";
    public const string PendingAgeSecondsName = "outbox.pending_age_seconds";
    public const string TypeTag = "type";

    private readonly Counter<long> _publishedTotal;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;

    public OutboxMetrics(
        IMeterFactory meterFactory,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;

        var meter = meterFactory.Create(MeterName);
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
            var db = scope.ServiceProvider.GetRequiredService<BookingDbContext>();

            var oldest = db.OutboxMessages
                .AsNoTracking()
                .Where(message => message.PublishedAt == null)
                .OrderBy(message => message.OccurredAt)
                .Select(message => (DateTimeOffset?)message.OccurredAt)
                .FirstOrDefault();

            if (oldest is null)
            {
                return 0;
            }

            var age = (_timeProvider.GetUtcNow() - oldest.Value).TotalSeconds;
            return age > 0 ? age : 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Metrik toplama DB hatasıyla patlamamalı; tur zaten hatayı loglar.
            return 0;
        }
    }
}
