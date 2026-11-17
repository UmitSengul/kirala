namespace Search.Api.Events;

/// <summary>
/// P20-A: <c>docs/contracts/events/item-deleted.v1.json</c> zarfı. Alan adları System.Text.Json Web
/// varsayılanıyla camelCase eşlenir; eksik/bozuk alanlar işleme hatasıdır (DLQ yoluna girer).
/// </summary>
public sealed record ItemDeletedEnvelope(
    Guid EventId,
    string? Type,
    int SchemaVersion,
    DateTimeOffset OccurredAt,
    string? Producer,
    string? TraceId,
    ItemDeletedPayload? Payload);

public sealed record ItemDeletedPayload(
    Guid ItemId,
    string? MarketId,
    Guid VendorId,
    DateTimeOffset DeletedAt);
