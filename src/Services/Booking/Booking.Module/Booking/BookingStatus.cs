namespace Booking.Api.Booking;

/// <summary>Rezervasyon yaşam döngüsü. P3a'da yalnız ilk üç durum geçişlidir (D-P3-7).</summary>
public enum BookingStatus
{
    PendingPayment,
    Confirmed,
    PickedUp,
    Returned,
    Completed,
    Cancelled,
    Expired,
    LateReturned,
}
