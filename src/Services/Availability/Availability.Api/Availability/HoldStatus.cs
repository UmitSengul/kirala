namespace Availability.Api.Availability;

/// <summary>Hold yaşam döngüsü: <c>Held → Confirmed | Released | Expired</c> (D-P2-8).</summary>
public enum HoldStatus
{
    Held,
    Confirmed,
    Released,
    Expired,
}
