namespace Payment.Api.Payments;

/// <summary>
/// D-P5-7 outbox kaydı. <c>Id</c> aynı zamanda olay zarfındaki <c>eventId</c>'dir;
/// capture/refund ile aynı transaction'da yazılır.
/// </summary>
public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public string Type { get; set; } = string.Empty;

    /// <summary>JSONB; <c>payment.captured</c>/<c>payment.refunded</c> v1 zarfı.</summary>
    public string Payload { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public int Attempts { get; set; }
}
