namespace Booking.Tests.Infrastructure;

/// <summary>
/// D-P6-3: Booking test host'larının Auth ayarları. Test imza anahtarı yalnız Development/Testing'de
/// verilebilir; Production ortamını sınayan testler anahtarsız yapılandırma kullanır.
/// </summary>
public static class TestAuth
{
    public static Dictionary<string, string?> Configuration(bool withTestSigningKey = true)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Auth:Issuer"] = TestTokens.Issuer,
            ["Auth:Audience"] = TestTokens.Audience,
            // P6-C1 (D-P6C-4): Payments:Mode=real host'ları servis istemcisi ister; testler
            // gerçek token endpoint'ine çıkmaz (sağlayıcı WithRealPayment'ta stub'lanır).
            ["Auth:ServiceClients:Payment:ClientId"] = "booking-payment",
            ["Auth:ServiceClients:Payment:ClientSecret"] = "test-service-secret",
            ["Auth:ServiceClients:Payment:TokenUrl"] =
                "http://keycloak.invalid/realms/kirala/protocol/openid-connect/token",
        };

        if (withTestSigningKey)
        {
            settings["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem;
        }

        return settings;
    }
}
