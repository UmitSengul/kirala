namespace Booking.Api.Booking;

/// <summary>Servis düzeyi hata kodları (HTTP eşlemesi A2'de).</summary>
public static class BookingErrors
{
    public const string MarketRequired = "market.required";
    public const string MarketUnknown = "market.unknown";
    public const string RequestInvalid = "request.invalid";
    public const string PeriodInvalid = "period.invalid";
    public const string PeriodInPast = "period.in_past";
    public const string ItemNotFound = "item.not_found";
    public const string CatalogUnavailable = "catalog.unavailable";
    public const string AvailabilityConflict = "availability.conflict";
    public const string AvailabilityUnavailable = "availability.unavailable";
    public const string PaymentDeclined = "payment.declined";
    public const string PaymentUnavailable = "payment.unavailable";

    /// <summary>P5-B: iptal iadesi başarısız; para iadesi manuel kuyruğa düşer.</summary>
    public const string PaymentRefundFailed = "payment.refund_failed";
    public const string HoldExpired = "hold.expired";
    public const string IdempotencyConflict = "idempotency.conflict";
    public const string BookingNotFound = "booking.not_found";
    public const string InvalidTransition = "booking.invalid_transition";
    public const string CancelWindowClosed = "booking.cancel_window_closed";
}
