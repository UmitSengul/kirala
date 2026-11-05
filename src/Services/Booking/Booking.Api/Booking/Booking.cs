namespace Booking.Api.Booking;

/// <summary>
/// Rezervasyon satırı. Fiyat, para birimi, pazar ve dönem istek anında snapshot edilir (ADR-0004).
/// <c>HoldId</c> ve <c>PaymentReference</c> iç durumdur; HTTP yanıtında gösterilmez.
/// </summary>
public sealed class Booking
{
    public Guid Id { get; set; }

    public Guid CustomerId { get; set; }

    public Guid ItemId { get; set; }

    public Guid VendorId { get; set; }

    /// <summary>Pazar kodu: US, DE, TR, RU.</summary>
    public string Market { get; set; } = string.Empty;

    public string Currency { get; set; } = string.Empty;

    public decimal DailyAmount { get; set; }

    public int Days { get; set; }

    public decimal TotalAmount { get; set; }

    public DateTimeOffset PeriodStart { get; set; }

    public DateTimeOffset PeriodEnd { get; set; }

    public BookingStatus Status { get; set; }

    public Guid? HoldId { get; set; }

    public string? PaymentReference { get; set; }

    public string? CancellationReason { get; set; }

    public Guid IdempotencyKey { get; set; }

    public string RequestHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>D-P3-7 durum makinesi; <c>Cancelled → Cancelled</c> yan etkisiz tekrar iptaldir.</summary>
    public bool CanTransitionTo(BookingStatus target) => Status switch
    {
        BookingStatus.PendingPayment => target is BookingStatus.Confirmed or BookingStatus.Cancelled,
        BookingStatus.Confirmed => target is BookingStatus.Cancelled,
        BookingStatus.Cancelled => target is BookingStatus.Cancelled,
        _ => false,
    };
}
