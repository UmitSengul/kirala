namespace Payment.Api.Payments;

/// <summary>Servis düzeyi hata kodları; HTTP eşlemesi <see cref="Problems"/> içinde.</summary>
public static class PaymentErrors
{
    public const string RequestInvalid = "request.invalid";
    public const string AmountInvalid = "amount.invalid";
    public const string CurrencyUnsupported = "currency.unsupported";
    public const string PaymentNotFound = "payment.not_found";
    public const string PaymentDeclined = "payment.declined";
    public const string PaymentUnavailable = "payment.unavailable";
    public const string InvalidTransition = "payment.invalid_transition";
    public const string IdempotencyConflict = "idempotency.conflict";
    public const string RefundExceedsAmount = "refund.exceeds_amount";
    public const string RefundPartialNotAllowed = "refund.partial_not_allowed";
    public const string SimulationNotAllowed = "simulation.not_allowed";
}
