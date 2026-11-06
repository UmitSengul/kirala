using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Kirala.Auth;

/// <summary>D-P6-1/3: Keycloak JWT doğrulama ayarları (<c>Auth</c> bölümü).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>
    /// Kabul edilen issuer'lar (D-P6-6 rev 3): ilk eleman JWKS/discovery adresidir (iç adres),
    /// kalanlar yalnız <c>iss</c> doğrulaması içindir (tarayıcı/smoke dış adresi). Tek elemanlı
    /// yapılandırma (<c>Auth:Issuer</c>) geriye dönük uyumludur.
    /// </summary>
    public IReadOnlyList<string> Issuers { get; init; } = [];

    /// <summary>JWKS/discovery için birincil issuer (ilk eleman).</summary>
    public string Issuer => Issuers.Count > 0 ? Issuers[0] : string.Empty;

    /// <summary>Keycloak access token <c>aud</c> değeri.</summary>
    public string Audience { get; init; } = string.Empty;

    /// <summary>
    /// P12-A (D-P12A-3): discovery/JWKS hattının güveneceği dev CA PEM yolu (<c>Auth:CaPath</c>).
    /// Boşsa mevcut davranış korunur (sistem güveni); doluysa yalnız bu CA'ya güvenilir ve
    /// sistem kökleri devre dışıdır. Test host'ları bu değeri vermez.
    /// </summary>
    public string? CaPath { get; init; }

    /// <summary>
    /// Yalnız Development/Testing'de dolu olabilir: test host'unun ürettiği public anahtar (PEM).
    /// Production'da doluysa startup hatası verilir (test anahtarı sızmasın, D-P6-3).
    /// </summary>
    public string? TestSigningKeyPem { get; init; }

    /// <summary>Yapılandırmayı okur ve zorunlu alanları doğrular; hata startup'ta yükselir.</summary>
    public static AuthOptions Read(IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection(SectionName);

        var issuers = section.GetSection("Issuers").GetChildren()
            .Select(child => child.Value?.Trim() ?? string.Empty)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Geriye dönük: Auth:Issuer tek değer olarak verilebilir (appsettings, test host'ları).
        var single = section["Issuer"]?.Trim();
        if (issuers.Count == 0 && !string.IsNullOrEmpty(single))
        {
            issuers.Add(single);
        }

        var options = new AuthOptions
        {
            Issuers = issuers,
            Audience = section["Audience"]?.Trim() ?? string.Empty,
            CaPath = section["CaPath"]?.Trim(),
            TestSigningKeyPem = section["TestSigningKeyPem"],
        };

        if (options.Issuer.Length == 0)
        {
            throw new InvalidOperationException(
                "Auth:Issuers (veya Auth:Issuer) tanımlı değil. Compose (Auth__Issuers__0, Auth__Issuers__1) "
                + "veya yerel geliştirme için appsettings doldurulmalı; JWT doğrulaması issuer olmadan çalışmaz.");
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
