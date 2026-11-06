using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Availability.Tests.Infrastructure;

/// <summary>
/// P6-C2 (D-P6C-6 deseninin Availability kopyası): test host'u kendi RSA 2048 anahtar çiftini
/// üretir; public PEM <c>Auth:TestSigningKeyPem</c> olarak verilir. Token'lar gerçek RS256
/// imzasıyla, canlı Keycloak claim biçimiyle (<c>sub</c>, <c>realm_access.roles</c>, <c>iss</c>,
/// <c>aud</c>, <c>exp</c>) üretilir. Varsayılan token <c>aud=availability-api</c> + <c>role=service</c>
/// taşır (AC-30).
/// </summary>
public static class TestServiceTokens
{
    public const string Issuer = "http://test-issuer";
    public const string Audience = "availability-api";
    public const string KeyId = "kirala-test";

    private static readonly RSA SigningKey = RSA.Create(2048);
    private static readonly RSA ForeignKey = RSA.Create(2048);
    private static readonly object SigningLock = new();

    /// <summary>Yalnız public anahtar; private anahtar test sürecinden dışarı çıkmaz.</summary>
    public static string PublicKeyPem { get; } = SigningKey.ExportSubjectPublicKeyInfoPem();

    /// <summary>Varsayılan: <c>service</c> rolü, 5 dk geçerli, <c>aud=availability-api</c>.</summary>
    public static string Create(string subject, params string[] roles)
        => CreateToken(subject, roles.Length == 0 ? ["service"] : roles, rolesAsString: null);

    public static string CreateWithRoles(string subject, params string[] roles)
        => CreateToken(subject, roles, rolesAsString: null);

    /// <summary>AC-32: <c>exp</c> 1 sn geçmiş.</summary>
    public static string CreateExpired(string subject, params string[] roles)
        => CreateToken(subject, roles.Length == 0 ? ["service"] : roles, rolesAsString: null,
            lifetime: TimeSpan.FromSeconds(-1));

    /// <summary>AC-32: imza başka bir RSA anahtarıyla üretildi.</summary>
    public static string CreateWithBadSignature(string subject, params string[] roles)
        => CreateToken(subject, roles.Length == 0 ? ["service"] : roles, rolesAsString: null,
            signingKey: ForeignKey);

    /// <summary>AC-31: geçerli imza, farklı audience (kullanıcı token'ı <c>kirala-api</c>).</summary>
    public static string CreateWithAudience(string audience, string subject, params string[] roles)
        => CreateToken(subject, roles, rolesAsString: null, audience: audience);

    /// <summary>Sınır biçimi: <c>aud</c> dizi olarak gelir.</summary>
    public static string CreateWithAudienceArray(string[] audiences, string subject, params string[] roles)
        => CreateToken(subject, roles, rolesAsString: null, audiences: audiences);

    /// <summary>Sınır biçimi: roller tek boşluklu string (<c>"customer service"</c>).</summary>
    public static string CreateWithRoleString(string roles, string subject)
        => CreateToken(subject, roles: null, rolesAsString: roles);

    private static string CreateToken(
        string? subject,
        string[]? roles,
        string? rolesAsString,
        string? issuer = null,
        string? audience = null,
        string[]? audiences = null,
        TimeSpan? lifetime = null,
        RSA? signingKey = null)
    {
        var now = TimeProvider.System.GetUtcNow();
        var expires = now.Add(lifetime ?? TimeSpan.FromMinutes(5));

        var realmAccess = new Dictionary<string, object?>(StringComparer.Ordinal);

        if (rolesAsString is not null)
        {
            realmAccess["roles"] = rolesAsString;
        }
        else
        {
            realmAccess["roles"] = roles is { Length: > 0 } ? roles : ["service"];
        }

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["iss"] = issuer ?? Issuer,
            ["iat"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["nbf"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["exp"] = expires.ToUnixTimeSeconds(),
            ["realm_access"] = realmAccess,
        };

        if (audiences is not null)
        {
            payload["aud"] = audiences;
        }
        else
        {
            payload["aud"] = audience ?? Audience;
        }

        if (subject is not null)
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
