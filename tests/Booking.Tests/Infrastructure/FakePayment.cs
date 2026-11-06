using Booking.Api.Booking.Ports;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// Ödeme fake'i: varsayılan onay; <c>decline</c> ile red; <c>Fail*</c> ile hata.
/// P18 (AC-4): iade çağrıları sırayla sonuç verebilsin diye kuyruk ve anahtar/referans kaydı eklendi.
/// </summary>
public sealed class FakePayment(bool decline = false) : IPaymentGateway
{
    private readonly object _gate = new();
    private readonly Queue<RefundOutcome> _refundOutcomes = new();
    private readonly List<string> _refundIdempotencyKeys = [];
    private readonly List<string> _refundReferences = [];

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

    /// <summary>İade çağrılarında gönderilen <c>Idempotency-Key</c>'ler, çağrı sırasıyla.</summary>
    public IReadOnlyList<string> RefundIdempotencyKeys
    {
        get
        {
            lock (_gate)
            {
                return [.. _refundIdempotencyKeys];
            }
        }
    }

    /// <summary>İade çağrılarında gönderilen ödeme referansları, çağrı sırasıyla.</summary>
    public IReadOnlyList<string> RefundReferences
    {
        get
        {
            lock (_gate)
            {
                return [.. _refundReferences];
            }
        }
    }

    /// <summary>Sonraki iade çağrıları için sırayla sonuçlar; kuyruk bitince <see cref="FailRefund"/> geçerlidir.</summary>
    public void EnqueueRefund(params RefundOutcome[] outcomes)
    {
        lock (_gate)
        {
            foreach (var outcome in outcomes)
            {
                _refundOutcomes.Enqueue(outcome);
            }
        }
    }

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

        RefundOutcome? queued;

        lock (_gate)
        {
            _refundReferences.Add(reference);
            _refundIdempotencyKeys.Add(idempotencyKey);
            queued = _refundOutcomes.Count > 0 ? _refundOutcomes.Dequeue() : null;
        }

        return Task.FromResult(
            queued
            ?? (FailRefund
                ? new RefundOutcome.Unavailable()
                : new RefundOutcome.Refunded($"refund_{Guid.NewGuid():N}")));
    }

    public Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _voidCalls);

        return Task.FromResult<VoidOutcome>(FailVoid
            ? new VoidOutcome.Unavailable()
            : new VoidOutcome.Voided());
    }
}
