using System.Security.Claims;
using System.Text.Json;

namespace Kirala.Auth;

/// <summary>D-P6-2/4 + D-P6C-3: claim okuma yardımcıları. Kimlik yalnız <c>sub</c>; roller Keycloak biçiminde.</summary>
public static class AuthClaims
{
    public const string Subject = "sub";
    public const string RealmAccess = "realm_access";
    public const string RealmRoles = "realm_access.roles";
    public const string Roles = "roles";

    /// <summary><c>sub</c> yoksa, boşsa veya UUID değilse <c>null</c> (AC-3).</summary>
    public static Guid? ReadCustomerId(ClaimsPrincipal principal)
        => Guid.TryParse(principal.FindFirst(Subject)?.Value, out var customerId)
            && customerId != Guid.Empty
                ? customerId
                : null;

    /// <summary>AC-4: <c>realm_access.roles</c> içinde <c>customer</c>.</summary>
    public static bool HasCustomerRole(ClaimsPrincipal principal)
        => HasRole(principal, AuthRoles.Customer);

    /// <summary>
    /// D-P6C-3: verilen rol principal'da var mı? Keycloak rol dizisi claim'lere ayrıştırılabilir
    /// (her rol ayrı claim) veya tek JSON nesnesi/boşluklu string olarak gelebilir; üç biçim de kabul edilir.
    /// </summary>
    public static bool HasRole(ClaimsPrincipal principal, string role)
        => HasClaimValue(principal, role, RealmRoles, Roles, RealmAccess);

    /// <summary>
    /// AC-22/D-P6C-2: <c>aud</c> claim'i verilen audience'ı taşıyor mu? Audience, JWT katmanında
    /// değil politikada doğrulanır; böylece imzası/issuer'ı geçerli kullanıcı token'ı 401 yerine
    /// 403 alır ve audience izolasyonu yine korunur.
    /// </summary>
    public static bool HasAudience(ClaimsPrincipal principal, string audience)
        => HasClaimValue(principal, audience, "aud");

    private static bool HasClaimValue(ClaimsPrincipal principal, string value, params string[] claimTypes)
    {
        foreach (var claimType in claimTypes)
        {
            foreach (var claim in principal.FindAll(claimType))
            {
                if (ContainsValue(claim.Value, value))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsValue(string? value, string expected)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (string.Equals(value, expected, StringComparison.Ordinal))
        {
            return true;
        }

        // Keycloak bazı mapper'larda rolleri tek boşluklu string olarak da üretir.
        foreach (var candidate in value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(candidate, expected, StringComparison.Ordinal))
            {
                return true;
            }
        }

        // JSON nesnesi ({"roles":[...]}) veya dizisi ([...]) claim değeri olarak geldiyse.
        var trimmed = value.AsSpan().TrimStart();

        if (trimmed.Length > 0 && trimmed[0] is '{' or '[')
        {
            try
            {
                using var document = JsonDocument.Parse(value);

                return JsonContainsValue(document.RootElement, expected);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool JsonContainsValue(JsonElement element, string expected)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                return element.EnumerateArray().Any(item => JsonContainsValue(item, expected));

            case JsonValueKind.Object:
                if (element.TryGetProperty("roles", out var roles))
                {
                    return JsonContainsValue(roles, expected);
                }

                return element.EnumerateObject().Any(property => JsonContainsValue(property.Value, expected));

            case JsonValueKind.String:
                var text = element.GetString();

                return text is not null
                    && text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Any(candidate => string.Equals(candidate, expected, StringComparison.Ordinal));

            default:
                return false;
        }
    }
}
