using Payment.Api.Payments;
using Payment.Api.Providers;

namespace Payment.Tests.Infrastructure;

/// <summary>
/// Sağlayıcı çağrı sayacı. AC-1 ve AC-12'nin "ikinci/tek sağlayıcı çağrısı yok" kanıtı;
/// davranış simüle sağlayıcıya delege edilir.
/// </summary>
public sealed class CountingPaymentProvider : IPaymentProvider
{
    private readonly SimulatedPaymentProvider _inner = new();
    private int _authorizeCalls;
    private int _captureCalls;
    private int _voidCalls;
    private int _refundCalls;

    public int AuthorizeCalls => Volatile.Read(ref _authorizeCalls);

    public int CaptureCalls => Volatile.Read(ref _captureCalls);

    public int VoidCalls => Volatile.Read(ref _voidCalls);

    public int RefundCalls => Volatile.Read(ref _refundCalls);

    public Task<ProviderOutcome> AuthorizeAsync(
        Money amount,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _authorizeCalls);
        return _inner.AuthorizeAsync(amount, simulation, cancellationToken);
    }

    public Task<ProviderOutcome> CaptureAsync(
        string providerReference,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _captureCalls);
        return _inner.CaptureAsync(providerReference, simulation, cancellationToken);
    }

    public Task<ProviderOutcome> VoidAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _voidCalls);
        return _inner.VoidAsync(providerReference, cancellationToken);
    }

    public Task<ProviderOutcome> RefundAsync(
        string providerReference,
        Money amount,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _refundCalls);
        return _inner.RefundAsync(providerReference, amount, cancellationToken);
    }
}
