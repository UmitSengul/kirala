using Booking.Api.Booking.Ports;

namespace Booking.Api.Booking.Payments;

/// <summary>Varsayılan/prod mod: gerçek ödeme servisi yapılandırılmadığında erişilemez.</summary>
public sealed class UnavailablePaymentGateway : IPaymentGateway
{
    public Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<PaymentOutcome>(new PaymentOutcome.Unavailable());

    public Task<CaptureOutcome> CaptureAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<CaptureOutcome>(new CaptureOutcome.Unavailable());

    public Task<RefundOutcome> RefundAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<RefundOutcome>(new RefundOutcome.Unavailable());

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
        => Task.FromResult<VoidOutcome>(new VoidOutcome.Unavailable());
}
