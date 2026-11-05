namespace Catalog.Api.Outbox;

/// <summary>
/// D-P4-2: Catalog outbox kaydı. <c>Id</c> aynı zamanda olay zarfındaki <c>eventId</c>'dir;
/// ürünle aynı <c>SaveChanges</c>/transaction içinde yazılır. Şema Booking/Payment ile aynıdır.
/// </summary>
public sealed class CatalogOutboxMessage
{
    public Guid Id { get; set; }

    public string Type { get; set; } = string.Empty;

    /// <summary>JSONB; <c>item-upserted.v1.json</c> zarfı.</summary>
    public string Payload { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public int Attempts { get; set; }
}
