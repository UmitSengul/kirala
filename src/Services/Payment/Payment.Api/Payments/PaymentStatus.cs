namespace Payment.Api.Payments;

/// <summary>D-P5-10 durumları: Authorized → Captured | Voided; Captured → Refunded; Declined terminal.</summary>
public enum PaymentStatus
{
    Authorized,
    Captured,
    Voided,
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
            _ => false,
        };
}
