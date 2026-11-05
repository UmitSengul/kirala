namespace Booking.Api.Booking;

/// <summary><c>booking.cancelled</c> v1 <c>payload.reason</c> değerleri (sözleşme enum'u).</summary>
public static class CancellationReasons
{
    public const string CustomerCancelled = "customer_cancelled";
    public const string PaymentDeclined = "payment_declined";
    public const string PaymentUnavailable = "payment_unavailable";
    public const string ConfirmFailed = "confirm_failed";
    public const string HoldExpired = "hold_expired";

    /// <summary>P3b reaper: süresi geçen <c>PendingPayment</c> kaydı (D-P3b-4).</summary>
    public const string PendingTimeout = "pending_timeout";
}
