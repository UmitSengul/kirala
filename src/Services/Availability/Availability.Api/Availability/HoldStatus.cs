namespace Availability.Api.Availability;

/// <summary>
/// Hold yaşam döngüsü: <c>Held → Confirmed | Released | Expired</c> (D-P2-8);
/// onaylı kayıt yalnız <c>CancelReservation</c> ile <c>Cancelled</c> olur (D-P3-13).
/// </summary>
public enum HoldStatus
{
    Held,
    Confirmed,
    Released,
    Expired,
    Cancelled,
}
