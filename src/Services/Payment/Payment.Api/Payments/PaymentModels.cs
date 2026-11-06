using Payment.Api.Providers;

namespace Payment.Api.Payments;

/// <summary>Authorize isteği (HTTP yüzeyi ile servis arasındaki sözleşme).</summary>
public sealed record AuthorizePaymentRequest(
    Guid BookingId,
    Guid CustomerId,
    decimal Amount,
    string Currency,
    Guid IdempotencyKey,
    SimulationOutcome Simulation);

/// <summary>Authorize sonucu: <c>Replayed</c> true ise 200, değilse 201 döner (AC-1).</summary>
public sealed record PaymentCreation(Payment Payment, bool Replayed);

/// <summary>
/// İade isteği: tutar boşsa kalan bakiye iade edilir (D-P17-3); kısmi tutar serbesttir.
/// Neden boşsa <c>customer_cancelled</c>.
/// </summary>
public sealed record RefundRequest(decimal? Amount, string? Reason);

public sealed record MoneyDto(decimal Amount, string Currency)
{
    public static MoneyDto From(Money money) => new(money.Amount, money.Currency);

    public static MoneyDto From(Payment payment) => new(payment.Amount, payment.Currency);

    public static MoneyDto From(Refund refund) => new(refund.Amount, refund.Currency);
}

public sealed record PaymentResponse(
    Guid Id,
    Guid BookingId,
    Guid CustomerId,
    string Status,
    MoneyDto Amount,
    MoneyDto RefundedAmount,
    string? ProviderReference,
    DateTimeOffset CreatedAt)
{
    public static PaymentResponse From(Payment payment) => new(
        payment.Id,
        payment.BookingId,
        payment.CustomerId,
        payment.Status.ToString(),
        MoneyDto.From(payment),
        new MoneyDto(payment.RefundedAmount, payment.Currency),
        payment.ProviderReference,
        payment.CreatedAt);
}

public sealed record RefundResponse(
    Guid Id,
    Guid PaymentId,
    string Status,
    MoneyDto Amount,
    string Reason,
    DateTimeOffset CreatedAt)
{
    public static RefundResponse From(Refund refund) => new(
        refund.Id,
        refund.PaymentId,
        refund.Status.ToString(),
        MoneyDto.From(refund),
        refund.Reason,
        refund.CreatedAt);
}
