namespace Booking.Api.Booking;

/// <summary><c>booking.cancelled</c> v1 <c>payload.reason</c> değerleri (sözleşme enum'u).</summary>
public static class CancellationReasons
{
    public const string CustomerCancelled = "customer_cancelled";
    public const string PaymentDeclined = "payment_declined";
    public const string PaymentUnavailable = "payment_unavailable";
    public const string ConfirmFailed = "confirm_failed";
    public const string HoldExpired = "hold_expired";
}
