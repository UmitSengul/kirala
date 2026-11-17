using Payment.Api.Payments;
using Payment.Api.Providers;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// K4: Payment sağlayıcı test çifti. Alanlar <see cref="ProviderOutcome"/>; varsayılan onay.
/// Eski HTTP simülasyon başlığının (X-Payment-Simulation) DI karşılığı.
/// </summary>
public sealed class FakePaymentProvider : IPaymentProvider
{
    public ProviderOutcome AuthorizeOutcome { get; set; } = new ProviderOutcome.Approved("provider-ref");

    public ProviderOutcome CaptureOutcome { get; set; } = new ProviderOutcome.Approved("provider-ref");

    public ProviderOutcome VoidOutcome { get; set; } = new ProviderOutcome.Approved("provider-ref");

    public ProviderOutcome RefundOutcome { get; set; } = new ProviderOutcome.Approved("provider-ref");

    public Task<ProviderOutcome> AuthorizeAsync(
        Money amount,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => Task.FromResult(AuthorizeOutcome);

    public Task<ProviderOutcome> CaptureAsync(
        string providerReference,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
        => Task.FromResult(CaptureOutcome);

    public Task<ProviderOutcome> VoidAsync(
        string providerReference,
        CancellationToken cancellationToken = default)
        => Task.FromResult(VoidOutcome);

    public Task<ProviderOutcome> RefundAsync(
        string providerReference,
        Money amount,
        CancellationToken cancellationToken = default)
        => Task.FromResult(RefundOutcome);
}
