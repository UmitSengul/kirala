namespace Search.Api.Configuration;

/// <summary>
/// P4-B: Search'in tüm operasyonel ayarları <c>Search__*</c> altında. Kuyruk adları testlerde
/// son eklenebilsin diye yapılandırılabilir; üretim varsayılanları spec 0008'dir.
/// </summary>
public sealed class SearchOptions
{
    public const string SectionName = "Search";

    /// <summary>
    /// Mongo bağlantı dizesinde veritabanı yoksa kullanılır. Compose
    /// <c>mongodb://mongo:27017</c> verir; testler dizeye veritabanını gömer.
    /// </summary>
    public string DatabaseName { get; set; } = "kirala_search";

    /// <summary>Test/API-only host'ları kapatır; kapatınca broker'a bağlanılmaz.</summary>
    public bool ConsumerEnabled { get; set; } = true;

    /// <summary>D-P4-7: indeks boşsa açılışta Catalog REST'ten doldur.</summary>
    public bool BackfillOnStartup { get; set; }

    public string ExchangeName { get; set; } = "kirala.events";

    public string QueueName { get; set; } = "search.item-upserted";

    /// <summary>
    /// P20-A (D-P25-4): topic exchange joker'i ile tüm <c>item.*</c> olayları tek kuyruğa düşer
    /// (<c>item.upserted</c> + <c>item.deleted</c>). Paylaşılan consumer seçenekleri çoklu anahtara
    /// çevrilmez; zarfın <c>type</c> alanını <c>ItemEventDispatcher</c> dağıtır.
    /// </summary>
    public string RoutingKey { get; set; } = "item.*";

    public string DeadLetterQueueName { get; set; } = "search.item-upserted.dlq";

    /// <summary>D-P4-12: tek tüketici, prefetch 10.</summary>
    public ushort Prefetch { get; set; } = 10;

    /// <summary>D-P4-6: DLQ eşiği.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Yeniden denemeler arasında kısa bekleme.</summary>
    public int RetryDelayMilliseconds { get; set; } = 500;

    /// <summary>D-P4-7: sayfa boyu (Catalog üst sınırı 100).</summary>
    public int BackfillPageSize { get; set; } = 100;
}
