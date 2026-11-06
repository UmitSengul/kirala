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
    {
        foreach (var claimType in new[] { RealmRoles, Roles })
        {
            foreach (var claim in principal.FindAll(claimType))
            {
                if (ContainsRole(claim.Value, role))
                {
                    return true;
                }
            }
        }

        foreach (var claim in principal.FindAll(RealmAccess))
        {
            if (ContainsRole(claim.Value, role))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsRole(string? value, string role)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (string.Equals(value, role, StringComparison.Ordinal))
        {
            return true;
        }

        // Keycloak bazı mapper'larda rolleri tek boşluklu string olarak da üretir.
        foreach (var candidate in value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(candidate, role, StringComparison.Ordinal))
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

                return JsonContainsRole(document.RootElement, role);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool JsonContainsRole(JsonElement element, string role)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                return element.EnumerateArray().Any(item => JsonContainsRole(item, role));

            case JsonValueKind.Object:
                if (element.TryGetProperty("roles", out var roles))
                {
                    return JsonContainsRole(roles, role);
                }

                return element.EnumerateObject().Any(property => JsonContainsRole(property.Value, role));

            case JsonValueKind.String:
                return string.Equals(element.GetString(), role, StringComparison.Ordinal);

            default:
                return false;
        }
    }
}
