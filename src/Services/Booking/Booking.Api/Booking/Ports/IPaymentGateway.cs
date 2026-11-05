namespace Booking.Api.Booking.Ports;

/// <summary>Authorize sonucu (D-P3-3/D-P3-4).</summary>
public abstract record PaymentOutcome
{
    public sealed record Authorized(string Reference) : PaymentOutcome;

    public sealed record Declined(string Code) : PaymentOutcome;

    public sealed record Unavailable : PaymentOutcome;
}

/// <summary>Void sonucu; iptal telafisinde kullanılır (D-P3-4).</summary>
public abstract record VoidOutcome
{
    public sealed record Voided : VoidOutcome;

    public sealed record NotFound : VoidOutcome;

    public sealed record Unavailable : VoidOutcome;
}

public interface IPaymentGateway
{
    Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default);
}
