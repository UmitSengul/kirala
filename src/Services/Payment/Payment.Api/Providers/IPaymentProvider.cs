namespace Payment.Api.Providers;

/// <summary>Sağlayıcı sonucu (D-P5-1): onay, red ya da geçici erişilemezlik.</summary>
public abstract record ProviderOutcome
{
    public sealed record Approved(string Reference) : ProviderOutcome;

    public sealed record Declined(string Code) : ProviderOutcome;

    public sealed record Unavailable : ProviderOutcome;
}

/// <summary>
/// Development'ta <c>X-Payment-Simulation</c> başlığının karşılığı. Üretimde başlık reddedilir;
/// bu değer yalnız test/simülasyon yolunda kullanılır.
/// </summary>
public enum SimulationOutcome
{
    Ok,
    Decline,
    Timeout,
}

/// <summary>
/// Gerçek PSP'nin P5'teki portu. Uygulama simüle edilir (D-P5-1); gerçek sağlayıcı P6+.
/// </summary>
public interface IPaymentProvider
{
    Task<ProviderOutcome> AuthorizeAsync(
        Payments.Money amount,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default);

    Task<ProviderOutcome> CaptureAsync(
        string providerReference,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default);

    Task<ProviderOutcome> VoidAsync(
        string providerReference,
        CancellationToken cancellationToken = default);

    Task<ProviderOutcome> RefundAsync(
        string providerReference,
        Payments.Money amount,
        CancellationToken cancellationToken = default);
}
