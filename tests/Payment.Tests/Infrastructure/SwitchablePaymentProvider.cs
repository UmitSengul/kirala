using Payment.Api.Payments;
using Payment.Api.Providers;

namespace Payment.Tests.Infrastructure;

/// <summary>
/// AC-7: iade sağlayıcı hatasını (503) ve ardından aynı anahtarla başarılı retry'ı sınamak için
/// iade çağrısı geçici olarak <see cref="ProviderOutcome.Unavailable"/> yapılabilen sağlayıcı.
/// Diğer çağrılar simüle sağlayıcıya delege edilir.
/// </summary>
public sealed class SwitchablePaymentProvider : IPaymentProvider
{
    private readonly SimulatedPaymentProvider _inner = new();
    private int _refundCalls;
    private volatile bool _refundUnavailable;

    public bool RefundUnavailable
    {
        get => _refundUnavailable;
        set => _refundUnavailable = value;
    }

    public int RefundCalls => Volatile.Read(ref _refundCalls);

    public Task<ProviderOutcome> AuthorizeAsync(
        Money amount,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => _inner.AuthorizeAsync(amount, simulation, cancellationToken);

    public Task<ProviderOutcome> CaptureAsync(
        string providerReference,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => _inner.CaptureAsync(providerReference, simulation, cancellationToken);

    public Task<ProviderOutcome> VoidAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
        => _inner.VoidAsync(providerReference, cancellationToken);

    public Task<ProviderOutcome> RefundAsync(
        string providerReference,
        Money amount,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _refundCalls);

        return _refundUnavailable
            ? Task.FromResult<ProviderOutcome>(new ProviderOutcome.Unavailable())
            : _inner.RefundAsync(providerReference, amount, cancellationToken);
    }
}
