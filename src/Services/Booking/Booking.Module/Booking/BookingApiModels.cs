namespace Booking.Api.Booking;

/// <summary>
/// <c>POST /api/bookings</c> gövdesi (booking.yaml). Alanlar nullable: eksik alan
/// <c>request.invalid</c> üretir, iş kuralı değil gövde doğrulaması bunu yakalar.
/// </summary>
internal sealed record CreateBookingBody(Guid? ItemId, BookingPeriodBody? Period);

internal sealed record BookingPeriodBody(DateTimeOffset? Start, DateTimeOffset? End);

/// <summary>
/// HTTP yanıtı (booking.yaml <c>Booking</c>). İç durum (<c>holdId</c>, <c>paymentReference</c>,
/// <c>customerId</c>) yanıta **girmez** (AC-1; varlık sızdırılmaz).
/// </summary>
public sealed record BookingResponse(
    Guid Id,
    string Status,
    Guid ItemId,
    string Market,
    string Currency,
    BookingPeriodResponse Period,
    BookingMoneyResponse Total)
{
    public static BookingResponse From(Booking booking) => new(
        booking.Id,
        booking.Status.ToString(),
        booking.ItemId,
        booking.Market,
        booking.Currency,
        new BookingPeriodResponse(booking.PeriodStart, booking.PeriodEnd),
        new BookingMoneyResponse(booking.TotalAmount, booking.Currency));
}

public sealed record BookingPeriodResponse(DateTimeOffset Start, DateTimeOffset End);

public sealed record BookingMoneyResponse(decimal Amount, string Currency);
