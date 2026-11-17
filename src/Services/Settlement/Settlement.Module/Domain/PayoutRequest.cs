namespace Settlement.Api.Domain;

/// <summary>
/// D-P27-1/2: payout <b>defter satırı değildir</b>; ayrı tabloda durum makinesiyle izlenir.
/// Defter append-only kalır, kullanılabilir bakiye iki kaynaktan hesaplanır
/// (<c>Σ vendor_amount − Σ payout(requested|paid)</c>).
/// </summary>
public sealed class PayoutRequest
{
    public Guid Id { get; set; }

    public Guid VendorId { get; set; }

    public string Currency { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public string Status { get; set; } = PayoutStatuses.Requested;

    /// <summary>D-P27-4: istemci anahtarı; unique. Aynı anahtar + gövde tekrarı aynı talebi döndürür.</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    public string? Note { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public Guid? DecidedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
