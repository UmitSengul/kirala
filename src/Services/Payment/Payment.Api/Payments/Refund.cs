namespace Payment.Api.Payments;

/// <summary>D-P5-10 <c>refunds</c> satırı. <c>IdempotencyKey</c> unique.</summary>
public sealed class Refund
{
    public Guid Id { get; set; }

    public Guid PaymentId { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public RefundStatus Status { get; set; }

    public string Reason { get; set; } = RefundReasons.CustomerCancelled;

    public Guid IdempotencyKey { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>İade nedeni; sözleşmedeki enum ile birebir aynı değerler.</summary>
public static class RefundReasons
{
    public const string CustomerCancelled = "customer_cancelled";
    public const string PendingTimeout = "pending_timeout";
    public const string Other = "other";

    public static bool IsKnown(string value) => value is CustomerCancelled or PendingTimeout or Other;
}
