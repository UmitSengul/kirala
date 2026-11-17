namespace Payment.Api.Providers;

/// <summary>
/// D-P5-1 mod doğrulaması: <c>simulated</c> yalnız Development; <c>unavailable</c> varsayılan/prod;
/// <c>real</c> P5'te yok (startup hatası). Bilinmeyen mod da startup hatasıdır.
/// </summary>
public static class PaymentProviderFactory
{
    public const string SimulatedMode = "simulated";
    public const string UnavailableMode = "unavailable";
    public const string RealMode = "real";

    public static IPaymentProvider Create(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = (configuration["Payment:Provider:Mode"] ?? UnavailableMode).Trim().ToLowerInvariant();

        return mode switch
        {
            SimulatedMode => environment.IsDevelopment()
                ? new SimulatedPaymentProvider()
                : throw new InvalidOperationException(
                    "Payment:Provider:Mode=simulated yalnız Development ortamında kullanılabilir."),
            UnavailableMode => new UnavailablePaymentProvider(),
            RealMode => throw new InvalidOperationException(
                "Payment:Provider:Mode=real P5'te uygulanmadı; gerçek PSP kapsam dışı."),
            _ => throw new InvalidOperationException(
                $"Bilinmeyen Payment:Provider:Mode: '{mode}'. Geçerli değerler: simulated, unavailable, real."),
        };
    }
}
