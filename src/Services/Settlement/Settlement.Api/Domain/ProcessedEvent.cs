namespace Settlement.Api.Domain;

/// <summary>D-P26-6: inbox. Aynı <c>eventId</c> ikinci kez işlenmez.</summary>
public sealed class ProcessedEvent
{
    public Guid EventId { get; set; }

    public string Type { get; set; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; set; }
}
