namespace Settlement.Api.Domain;

/// <summary>
/// AC-1/AC-3: satış anında snapshot'lanan booking kaydı. Defter satırlarının para birimi, satıcısı
/// ve komisyon oranı buradan doğrulanır; config sonradan değişse geçmiş bozulmaz (D-P26-4).
/// </summary>
public sealed class BookingRecord
{
    public Guid BookingId { get; set; }

    public Guid VendorId { get; set; }

    public string MarketId { get; set; } = string.Empty;

    public Guid ItemId { get; set; }

    public string Currency { get; set; } = string.Empty;

    public decimal Gross { get; set; }

    public decimal CommissionRate { get; set; }

    public DateTimeOffset ConfirmedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
