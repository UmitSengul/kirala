namespace Settlement.Api.Domain;

/// <summary>
/// D-P26-3: append-only defter satırı. İşaret kuralı: satış pozitif, iade negatif
/// (<c>gross</c>, <c>commission</c>, <c>vendor_amount</c>). Satır silinmez/güncellenmez.
/// </summary>
public sealed class LedgerEntry
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public Guid VendorId { get; set; }

    public string MarketId { get; set; } = string.Empty;

    public string Kind { get; set; } = LedgerKinds.Sale;

    public decimal Gross { get; set; }

    public decimal Commission { get; set; }

    public decimal VendorAmount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public decimal CommissionRate { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>D-P26-6: kaynak olayın kimliği; unique. Aynı olay iki satır yazamaz.</summary>
    public Guid SourceEventId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
