using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Settlement.Tests.Infrastructure;

/// <summary>
/// P20-B (D-P26-10): Catalog deseninin kopyası — test host'u kendi RSA 2048 anahtar çiftini üretir;
/// public PEM <c>Auth:TestSigningKeyPem</c> olarak verilir. Token'lar gerçek RS256 imzasıyla
/// üretilir; imza/issuer/audience/süre yolu üretimle aynıdır (ortak test projesi borç #47).
/// </summary>
public static class TestTokens
{
    public const string Issuer = "http://test-issuer";
    public const string Audience = "kirala-api";
    public const string KeyId = "kirala-test";

    private static readonly RSA SigningKey = RSA.Create(2048);
    private static readonly RSA ForeignKey = RSA.Create(2048);
    private static readonly object SigningLock = new();

    public static string PublicKeyPem { get; } = SigningKey.ExportSubjectPublicKeyInfoPem();

    public static string Create(string subject, params string[] roles)
        => CreateToken(subject, roles.Length == 0 ? ["customer"] : roles);

    public static string CreateWithRoles(string subject, params string[] roles)
        => CreateToken(subject, roles);

    public static string CreateWithAudience(string audience, string subject, params string[] roles)
        => CreateToken(subject, roles, audience: audience);

    public static string CreateWithBadSignature(string subject, params string[] roles)
        => CreateToken(subject, roles, signingKey: ForeignKey);

    private static string CreateToken(
        string subject,
        string[] roles,
        string issuer = Issuer,
        string audience = Audience,
        TimeSpan? lifetime = null,
        RSA? signingKey = null)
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
            ["sub"] = subject,
            ["realm_access"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["roles"] = roles,
            },
        };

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
