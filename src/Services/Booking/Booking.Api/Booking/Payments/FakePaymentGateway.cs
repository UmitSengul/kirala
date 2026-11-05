using Booking.Api.Booking.Ports;

namespace Booking.Api.Booking.Payments;

/// <summary>
/// D-P3-3 fake modu: her zaman onaylar; <c>PaymentFake:Decline=true</c> ile reddeder.
/// Capture/refund da simüle edilir; yalnız testlerde ve Development'ta kaydedilir (Program).
/// </summary>
public sealed class FakePaymentGateway(bool decline = false) : IPaymentGateway
{
    public Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<PaymentOutcome>(decline
            ? new PaymentOutcome.Declined("card_declined")
            : new PaymentOutcome.Authorized($"pay_{Guid.NewGuid():N}"));

    public Task<CaptureOutcome> CaptureAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<CaptureOutcome>(decline
            ? new CaptureOutcome.Declined("card_declined")
            : new CaptureOutcome.Captured());

    public Task<RefundOutcome> RefundAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<RefundOutcome>(
            new RefundOutcome.Refunded($"refund_{Guid.NewGuid():N}"));

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
        => Task.FromResult<VoidOutcome>(new VoidOutcome.Voided());
}
