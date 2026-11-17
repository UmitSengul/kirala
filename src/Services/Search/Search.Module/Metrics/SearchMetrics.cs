using System.Diagnostics.Metrics;
using Kirala.Messaging.Consumer;

namespace Search.Api.Metrics;

/// <summary>D-P4-9: <c>Kirala.Search</c> meter'ı. DLQ olayını paylaşılan host bildirir.</summary>
public sealed class SearchMetrics : IConsumerObserver
{
    public const string MeterName = "Kirala.Search";
    public const string IndexedTotalName = "search.indexed_total";
    public const string DeletedTotalName = "search.deleted_total";
    public const string InboxDuplicatesTotalName = "search.inbox_duplicates_total";
    public const string DlqTotalName = "search.dlq_total";
    public const string BackfillItemsTotalName = "search.backfill_items_total";

    private readonly Counter<long> _indexedTotal;
    private readonly Counter<long> _deletedTotal;
    private readonly Counter<long> _inboxDuplicatesTotal;
    private readonly Counter<long> _dlqTotal;
    private readonly Counter<long> _backfillItemsTotal;

    public SearchMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);

        _indexedTotal = meter.CreateCounter<long>(
            IndexedTotalName,
            unit: "{item}",
            description: "İndekse yazılan item.upserted olayı sayısı.");
        _deletedTotal = meter.CreateCounter<long>(
            DeletedTotalName,
            unit: "{item}",
            description: "İndeksten silinen item.deleted olayı sayısı.");
        _inboxDuplicatesTotal = meter.CreateCounter<long>(
            InboxDuplicatesTotalName,
            unit: "{message}",
            description: "Inbox'ta daha önce görülen olay sayısı.");
        _dlqTotal = meter.CreateCounter<long>(
            DlqTotalName,
            unit: "{message}",
            description: "DLQ'ya taşınan mesaj sayısı.");
        _backfillItemsTotal = meter.CreateCounter<long>(
            BackfillItemsTotalName,
            unit: "{item}",
            description: "Backfill'in indekse yazdığı ürün sayısı.");
    }

    public void RecordIndexed() => _indexedTotal.Add(1);

    public void RecordDeleted() => _deletedTotal.Add(1);

    public void RecordInboxDuplicate() => _inboxDuplicatesTotal.Add(1);

    public void RecordBackfill(int count)
    {
        if (count > 0)
        {
            _backfillItemsTotal.Add(count);
        }
    }

    public void OnDeadLettered(string queueName, string reason) => _dlqTotal.Add(1);
}
