namespace Kirala.Messaging.Consumer;

/// <summary>
/// D-P4-12: servis bağımsız tüketici ayarları. Kuyruk/exchange adları ve deneme eşiği
/// servis tarafından doldurulur; paylaşılan host yalnız bu değerleri uygular.
/// </summary>
public sealed class RabbitMqConsumerOptions
{
    /// <summary>Kapalıyken host broker'a bağlanmaz (test/API-only host'ları).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Topic exchange; üretimde <c>kirala.events</c>.</summary>
    public string ExchangeName { get; set; } = "kirala.events";

    /// <summary>Servisin sahip olduğu kalıcı kuyruk.</summary>
    public string QueueName { get; set; } = string.Empty;

    /// <summary>Exchange bağlama anahtarı; üretimde olay tipidir (<c>item.upserted</c>).</summary>
    public string RoutingKey { get; set; } = string.Empty;

    /// <summary>
    /// D-P26-7: tek kuyruğun bağlanacağı birden çok routing anahtarı. Boşsa geriye uyumlu
    /// <see cref="RoutingKey"/> tek anahtar olarak kullanılır; doluysa <see cref="RoutingKey"/>
    /// yok sayılır. Search/Booking tek anahtar kullanımını değiştirmez.
    /// </summary>
    public string[] RoutingKeys { get; set; } = [];

    /// <summary>Kuyruğun bağlanacağı etkin anahtarlar (boşluklar kırpılır, tekrarlar atılır).</summary>
    public IReadOnlyList<string> EffectiveRoutingKeys
    {
        get
        {
            if (RoutingKeys is { Length: > 0 })
            {
                return RoutingKeys
                    .Select(key => key?.Trim() ?? string.Empty)
                    .Where(key => key.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }

            return string.IsNullOrWhiteSpace(RoutingKey) ? [] : [RoutingKey];
        }
    }

    /// <summary>Boşsa <c>{QueueName}.dlq</c> kullanılır.</summary>
    public string DeadLetterQueueName { get; set; } = string.Empty;

    /// <summary>D-P4-12: tek tüketici için 10.</summary>
    public ushort Prefetch { get; set; } = 10;

    /// <summary>D-P4-6: bu sayıya ulaşan mesaj DLQ'ya taşınır.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Yeniden denemeden önce kısa bekleme; testler 0 verir.</summary>
    public int RetryDelayMilliseconds { get; set; } = 500;

    /// <summary>Bağlantı koptuğunda yeniden bağlanma aralığı.</summary>
    public int ReconnectDelaySeconds { get; set; } = 5;

    /// <summary>Broker'da görünen bağlantı adı (teşhis).</summary>
    public string ConnectionName { get; set; } = "kirala-consumer";

    public string EffectiveDeadLetterQueueName =>
        string.IsNullOrWhiteSpace(DeadLetterQueueName) ? QueueName + ".dlq" : DeadLetterQueueName;
}
