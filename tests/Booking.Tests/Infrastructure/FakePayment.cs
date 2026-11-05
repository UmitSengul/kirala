using Booking.Api.Booking.Ports;

namespace Booking.Tests.Infrastructure;

/// <summary>Ödeme fake'i: varsayılan onay; <c>decline</c> ile red; <c>FailVoid</c> ile void hatası.</summary>
public sealed class FakePayment(bool decline = false) : IPaymentGateway
{
    private int _authorizeCalls;
    private int _voidCalls;

    public bool Decline { get; set; } = decline;

    public bool FailVoid { get; set; }

    public int AuthorizeCalls => Volatile.Read(ref _authorizeCalls);

    public int VoidCalls => Volatile.Read(ref _voidCalls);

    public Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _authorizeCalls);

        return Task.FromResult<PaymentOutcome>(Decline
            ? new PaymentOutcome.Declined("card_declined")
            : new PaymentOutcome.Authorized($"pay_{Guid.NewGuid():N}"));
    }

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _voidCalls);

        return Task.FromResult<VoidOutcome>(FailVoid
            ? new VoidOutcome.Unavailable()
            : new VoidOutcome.Voided());
    }
}
