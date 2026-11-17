using Kirala.Contracts.Payment;

namespace Booking.Tests.Infrastructure;

/// <summary>K4: süreç içi <see cref="IPaymentService"/> test çifti (sonuç/gecikme/istisna enjekte edilir).</summary>
public sealed class FakePaymentService : IPaymentService
{
    public Func<CancellationToken, Task<PaymentAuthorizationResult>>? Authorize { get; set; }

    public Func<CancellationToken, Task<PaymentCaptureResult>>? Capture { get; set; }

    public Func<CancellationToken, Task<PaymentRefundResult>>? Refund { get; set; }

    public Func<CancellationToken, Task<PaymentVoidResult>>? Void { get; set; }

    public Task<PaymentAuthorizationResult> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        decimal amount,
        string currency,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Authorize?.Invoke(cancellationToken) ?? Task.FromResult<PaymentAuthorizationResult>(
            new PaymentAuthorizationResult.Unavailable());

    public Task<PaymentCaptureResult> CaptureAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
        => Capture?.Invoke(cancellationToken) ?? Task.FromResult<PaymentCaptureResult>(new PaymentCaptureResult.Unavailable());

    public Task<PaymentRefundResult> RefundAsync(
        Guid paymentId,
        string reason,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => Refund?.Invoke(cancellationToken) ?? Task.FromResult<PaymentRefundResult>(new PaymentRefundResult.Unavailable());

    public Task<PaymentVoidResult> VoidAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
        => Void?.Invoke(cancellationToken) ?? Task.FromResult<PaymentVoidResult>(new PaymentVoidResult.Unavailable());
}
