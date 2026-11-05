namespace Payment.Api.Payments;

/// <summary>D-P5-10 <c>payments</c> satırı. <c>Id</c> uygulama tarafından üretilir.</summary>
public sealed class Payment
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public Guid CustomerId { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public PaymentStatus Status { get; set; }

    public string? ProviderReference { get; set; }

    public Guid IdempotencyKey { get; set; }

    /// <summary>D-P5-5: authorize isteğinin <c>sha256(bookingId|customerId|amount|currency)</c> özeti.</summary>
    public string RequestHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
