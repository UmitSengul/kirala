using Booking.Api.Booking.Ports;

namespace Booking.Tests.Infrastructure;

/// <summary>Ödeme fake'i: varsayılan onay; <c>decline</c> ile red; <c>Fail*</c> ile hata.</summary>
public sealed class FakePayment(bool decline = false) : IPaymentGateway
{
    private int _authorizeCalls;
    private int _captureCalls;
    private int _refundCalls;
    private int _voidCalls;

    public bool Decline { get; set; } = decline;

    public bool FailVoid { get; set; }

    public bool FailCapture { get; set; }

    public bool FailRefund { get; set; }

    public int AuthorizeCalls => Volatile.Read(ref _authorizeCalls);

    public int CaptureCalls => Volatile.Read(ref _captureCalls);

    public int RefundCalls => Volatile.Read(ref _refundCalls);

    public int VoidCalls => Volatile.Read(ref _voidCalls);

    public Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _authorizeCalls);

        return Task.FromResult<PaymentOutcome>(Decline
            ? new PaymentOutcome.Declined("card_declined")
            : new PaymentOutcome.Authorized($"pay_{Guid.NewGuid():N}"));
    }

    public Task<CaptureOutcome> CaptureAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _captureCalls);

        return Task.FromResult<CaptureOutcome>(FailCapture
            ? new CaptureOutcome.Unavailable()
            : Decline
                ? new CaptureOutcome.Declined("card_declined")
                : new CaptureOutcome.Captured());
    }

    public Task<RefundOutcome> RefundAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _refundCalls);

        return Task.FromResult<RefundOutcome>(FailRefund
            ? new RefundOutcome.Unavailable()
            : new RefundOutcome.Refunded($"refund_{Guid.NewGuid():N}"));
    }

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _voidCalls);

        return Task.FromResult<VoidOutcome>(FailVoid
            ? new VoidOutcome.Unavailable()
            : new VoidOutcome.Voided());
    }
}
