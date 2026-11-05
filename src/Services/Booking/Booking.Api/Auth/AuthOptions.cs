namespace Booking.Api.Auth;

/// <summary>D-P6-1/3: Keycloak JWT doğrulama ayarları (<c>Auth</c> bölümü).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Tek issuer (D-P6-6): <c>http://keycloak:8081/realms/kirala</c>; compose env ile dolar.</summary>
    public string Issuer { get; init; } = string.Empty;

    /// <summary>Keycloak access token <c>aud</c> değeri.</summary>
    public string Audience { get; init; } = string.Empty;

    /// <summary>
    /// Yalnız Development/Testing'de dolu olabilir: test host'unun ürettiği public anahtar (PEM).
    /// Production'da doluysa startup hatası verilir (test anahtarı sızmasın, D-P6-3).
    /// </summary>
    public string? TestSigningKeyPem { get; init; }

    /// <summary>Yapılandırmayı okur ve zorunlu alanları doğrular; hata startup'ta yükselir.</summary>
    public static AuthOptions Read(IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection(SectionName);

        var options = new AuthOptions
        {
            Issuer = section["Issuer"]?.Trim() ?? string.Empty,
            Audience = section["Audience"]?.Trim() ?? string.Empty,
            TestSigningKeyPem = section["TestSigningKeyPem"],
        };

        if (options.Issuer.Length == 0)
        {
            throw new InvalidOperationException(
                "Auth:Issuer tanımlı değil. Compose (Auth__Issuer) veya yerel geliştirme için "
                + "appsettings Auth:Issuer doldurulmalı; JWT doğrulaması issuer olmadan çalışmaz.");
        }

        if (options.Audience.Length == 0)
        {
            throw new InvalidOperationException(
                "Auth:Audience tanımlı değil. Keycloak access token audience'ı (kirala-api) zorunludur.");
        }

        if (!string.IsNullOrWhiteSpace(options.TestSigningKeyPem)
            && !environment.IsDevelopment()
            && !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                "Auth:TestSigningKeyPem yalnız Development/Testing ortamlarında kullanılabilir; "
                + $"mevcut ortam: {environment.EnvironmentName}. Test anahtarı üretimde kullanılamaz.");
        }

        return options;
    }
}
