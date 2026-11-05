using Booking.Api.Booking.Ports;

namespace Booking.Api.Booking.Payments;

/// <summary>
/// D-P3-3 fake modu: her zaman onaylar; <c>PaymentFake:Decline=true</c> ile reddeder.
/// Yalnız Development'ta kaydedilir (Program).
/// </summary>
public sealed class FakePaymentGateway(bool decline = false) : IPaymentGateway
{
    public Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Task.FromResult<PaymentOutcome>(decline
            ? new PaymentOutcome.Declined("card_declined")
            : new PaymentOutcome.Authorized($"pay_{Guid.NewGuid():N}"));

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
        => Task.FromResult<VoidOutcome>(new VoidOutcome.Voided());
}
