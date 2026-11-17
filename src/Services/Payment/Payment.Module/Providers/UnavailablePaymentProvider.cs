using Payment.Api.Payments;

namespace Payment.Api.Providers;

/// <summary>
/// D-P5-1 <c>unavailable</c> modu (varsayılan/prod): tüm sağlayıcı çağrıları geçici hatadır;
/// Payment <c>503 payment.unavailable</c> döner ve hiçbir durum değişmez.
/// </summary>
public sealed class UnavailablePaymentProvider : IPaymentProvider
{
    public Task<ProviderOutcome> AuthorizeAsync(
        Money amount,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(new ProviderOutcome.Unavailable());

    public Task<ProviderOutcome> CaptureAsync(
        string providerReference,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(new ProviderOutcome.Unavailable());

    public Task<ProviderOutcome> VoidAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(new ProviderOutcome.Unavailable());

    public Task<ProviderOutcome> RefundAsync(
        string providerReference,
        Money amount,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(new ProviderOutcome.Unavailable());
}
