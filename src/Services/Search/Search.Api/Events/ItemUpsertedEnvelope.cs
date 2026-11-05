namespace Search.Api.Events;

/// <summary>
/// <c>docs/contracts/events/item-upserted.v1.json</c> zarfı. Alan adları System.Text.Json Web
/// varsayılanıyla camelCase eşlenir; eksik/bozuk alanlar işleme hatasıdır (DLQ yoluna girer).
/// </summary>
public sealed record ItemUpsertedEnvelope(
    Guid EventId,
    string? Type,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    string? Producer,
    string? TraceId,
    ItemUpsertedPayload? Payload);

public sealed record ItemUpsertedPayload(
    Guid ItemId,
    string? MarketId,
    string? Title,
    Guid VendorId,
    ItemPrice? Price,
    string? ImageUrl,
    DateTimeOffset UpdatedAt);

public sealed record ItemPrice(decimal Amount, string? Currency);
