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
        };

        if (withTestSigningKey)
        {
            settings["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem;
        }

        return settings;
    }
}
