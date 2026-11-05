using MongoDB.Bson.Serialization.Attributes;

namespace Search.Api.Data;

/// <summary>
/// D-P4-5: idempotency defteri. <c>_id = eventId</c>; aynı olay ikinci kez işlenmez. Inbox
/// insert'i indeks yazımından sonra yapılır: arada çökme veri kaybı değil, zararsız yeniden işleme üretir.
/// </summary>
public sealed class InboxDocument
{
    [BsonId]
    public Guid Id { get; set; }

    [BsonElement("type")]
    public string Type { get; set; } = string.Empty;

    [BsonElement("itemId")]
    public Guid ItemId { get; set; }

    [BsonElement("receivedAt")]
    public DateTimeOffset ReceivedAt { get; set; }
}
