using Booking.Api.Booking.Ports;

namespace Booking.Api.Booking.Payments;

/// <summary>Varsayılan/prod mod: gerçek ödeme servisi P4'te (D-P3-3).</summary>
public sealed class UnavailablePaymentGateway : IPaymentGateway
{
    public Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<PaymentOutcome>(new PaymentOutcome.Unavailable());

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
        => Task.FromResult<VoidOutcome>(new VoidOutcome.Unavailable());
}
