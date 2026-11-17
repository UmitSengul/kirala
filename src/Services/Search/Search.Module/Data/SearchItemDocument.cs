using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Search.Api.Data;

/// <summary>
/// D-P4-2/D-P4-4: arama read model'inin tek dokümanı. <c>_id = itemId</c>; tam anlık görüntüdür.
/// Para <see cref="Decimal128"/> olarak saklanır (double/float yasak).
/// </summary>
public sealed class SearchItemDocument
{
    [BsonId]
    public Guid Id { get; set; }

    [BsonElement("marketId")]
    public string MarketId { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("vendorId")]
    public Guid VendorId { get; set; }

    [BsonElement("price")]
    public SearchPriceDocument Price { get; set; } = new();

    [BsonElement("imageUrl")]
    public string? ImageUrl { get; set; }

    /// <summary>Kaynak sistemdeki son değişiklik; eski olay indeksi geriye çekmez.</summary>
    [BsonElement("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Read model'e yazıldığı an (operasyonel).</summary>
    [BsonElement("indexedAt")]
    public DateTimeOffset IndexedAt { get; set; }
}

public sealed class SearchPriceDocument
{
    [BsonElement("amount")]
    public Decimal128 Amount { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = string.Empty;
}
