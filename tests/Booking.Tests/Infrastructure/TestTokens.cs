using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// D-P6-3: test host'u kendi RSA 2048 anahtar çiftini üretir; public PEM
/// <c>Auth:TestSigningKeyPem</c> olarak verilir. Token'lar gerçek RS256 imzasıyla üretilir;
/// böylece testler de üretimdeki imza/issuer/audience/süre yolunu koşar (sahte handler yok).
/// Claim biçimi canlı Keycloak token'ıyla aynıdır: <c>sub</c>, <c>realm_access.roles</c>, <c>iss</c>,
/// <c>aud</c>, <c>exp</c>.
/// </summary>
public static class TestTokens
{
    public const string Issuer = "http://test-issuer";
    public const string Audience = "kirala-api";
    public const string KeyId = "kirala-test";

    private static readonly RSA SigningKey = RSA.Create(2048);
    private static readonly RSA ForeignKey = RSA.Create(2048);
    private static readonly object SigningLock = new();

    /// <summary>Yalnız public anahtar; private anahtar test sürecinden dışarı çıkmaz.</summary>
    public static string PublicKeyPem { get; } = SigningKey.ExportSubjectPublicKeyInfoPem();

    /// <summary>Varsayılan: <c>customer</c> rolü, 5 dk geçerli.</summary>
    public static string Create(string subject, params string[] roles)
        => CreateToken(subject, roles.Length == 0 ? ["customer"] : roles);

    public static string CreateWithRoles(string subject, params string[] roles)
        => CreateToken(subject, roles);

    /// <summary>AC-3 sınır değeri: token geçerli ama <c>sub</c> claim'i yok.</summary>
    public static string CreateWithoutSubject(params string[] roles)
        => CreateToken(subject: null, roles.Length == 0 ? ["customer"] : roles);

    /// <summary>AC-2 sınır değeri: <c>exp</c> 1 sn geçmiş.</summary>
    public static string CreateExpired(string subject, params string[] roles)
        => CreateToken(subject, roles, lifetime: TimeSpan.FromSeconds(-1));

    public static string CreateWithIssuer(string issuer, string subject, params string[] roles)
        => CreateToken(subject, roles, issuer: issuer);

    public static string CreateWithAudience(string audience, string subject, params string[] roles)
        => CreateToken(subject, roles, audience: audience);

    /// <summary>AC-2: imza başka bir RSA anahtarıyla üretildi.</summary>
    public static string CreateWithBadSignature(string subject, params string[] roles)
        => CreateToken(subject, roles, signingKey: ForeignKey);

    private static string CreateToken(
        string? subject,
        string[] roles,
        string issuer = Issuer,
        string audience = Audience,
        TimeSpan? lifetime = null,
        RSA? signingKey = null,
        bool includeSubject = true)
    {
        var now = TimeProvider.System.GetUtcNow();
        var expires = now.Add(lifetime ?? TimeSpan.FromMinutes(5));

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["iss"] = issuer,
            ["aud"] = audience,
            ["iat"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["nbf"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["exp"] = expires.ToUnixTimeSeconds(),
            ["realm_access"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["roles"] = roles,
            },
        };

        if (includeSubject)
        {
            payload["sub"] = subject;
        }

        var header = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["alg"] = "RS256",
            ["typ"] = "JWT",
            ["kid"] = KeyId,
        };

        var signingInput = Base64Url(JsonSerializer.SerializeToUtf8Bytes(header))
            + "."
            + Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload));

        var key = signingKey ?? SigningKey;
        byte[] signature;

        lock (SigningLock)
        {
            signature = key.SignData(
                Encoding.ASCII.GetBytes(signingInput),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
        }

        return signingInput + "." + Base64Url(signature);
    }

    private static string Base64Url(byte[] bytes)
        => Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
