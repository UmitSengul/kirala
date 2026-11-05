using Payment.Api.Payments;

namespace Payment.Api.Providers;

/// <summary>
/// D-P5-1 simüle sağlayıcı: sonuç istekteki <see cref="SimulationOutcome"/> ile belirlenir.
/// <c>timeout</c> geçici hatadır (durum değişmez); <c>decline</c> reddir.
/// </summary>
public sealed class SimulatedPaymentProvider : IPaymentProvider
{
    public Task<ProviderOutcome> AuthorizeAsync(
        Money amount,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(simulation switch
        {
            SimulationOutcome.Decline => new ProviderOutcome.Declined("simulated_declined"),
            SimulationOutcome.Timeout => new ProviderOutcome.Unavailable(),
            _ => new ProviderOutcome.Approved($"sim_{Guid.NewGuid():N}"),
        });

    public Task<ProviderOutcome> CaptureAsync(
        string providerReference,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(simulation switch
        {
            SimulationOutcome.Decline => new ProviderOutcome.Declined("simulated_declined"),
            SimulationOutcome.Timeout => new ProviderOutcome.Unavailable(),
            _ => new ProviderOutcome.Approved(providerReference),
        });

    public Task<ProviderOutcome> VoidAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(new ProviderOutcome.Approved(providerReference));

    public Task<ProviderOutcome> RefundAsync(
        string providerReference,
        Money amount,
        CancellationToken cancellationToken = default)
        => Task.FromResult<ProviderOutcome>(new ProviderOutcome.Approved(providerReference));
}
