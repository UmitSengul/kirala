namespace Payment.Api.Payments;

/// <summary>
/// D-P5-10 + D-P17-2 durumları: Authorized → Captured | Voided; Captured → PartiallyRefunded → Refunded;
/// Declined terminal.
/// </summary>
public enum PaymentStatus
{
    Authorized,
    Captured,
    Voided,
    PartiallyRefunded,
    Refunded,
    Declined,
}

public static class PaymentTransitions
{
    public static bool CanTransitionTo(this PaymentStatus source, PaymentStatus target)
        => (source, target) switch
        {
            (PaymentStatus.Authorized, PaymentStatus.Captured) => true,
            (PaymentStatus.Authorized, PaymentStatus.Voided) => true,
            (PaymentStatus.Captured, PaymentStatus.Refunded) => true,
            (PaymentStatus.Captured, PaymentStatus.PartiallyRefunded) => true,
            (PaymentStatus.PartiallyRefunded, PaymentStatus.PartiallyRefunded) => true,
            (PaymentStatus.PartiallyRefunded, PaymentStatus.Refunded) => true,
            _ => false,
        };
}
