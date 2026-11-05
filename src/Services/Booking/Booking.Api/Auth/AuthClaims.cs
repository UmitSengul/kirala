using System.Security.Claims;
using System.Text.Json;

namespace Booking.Api.Auth;

/// <summary>D-P6-2/4: claim okuma yardımcıları. Kimlik yalnız <c>sub</c>; roller Keycloak biçiminde.</summary>
public static class AuthClaims
{
    public const string Subject = "sub";
    public const string RealmAccess = "realm_access";
    public const string RealmRoles = "realm_access.roles";
    public const string Roles = "roles";
    public const string CustomerRole = "customer";

    /// <summary><c>sub</c> yoksa, boşsa veya UUID değilse <c>null</c> (AC-3).</summary>
    public static Guid? ReadCustomerId(ClaimsPrincipal principal)
        => Guid.TryParse(principal.FindFirst(Subject)?.Value, out var customerId)
            && customerId != Guid.Empty
                ? customerId
                : null;

    /// <summary>
    /// AC-4: <c>realm_access.roles</c> içinde <c>customer</c>. Keycloak rol dizisi claim'lere
    /// ayrıştırılabilir (her rol ayrı claim) veya tek JSON nesnesi/boşluklu string olarak gelebilir;
    /// üç biçim de kabul edilir.
    /// </summary>
    public static bool HasCustomerRole(ClaimsPrincipal principal)
    {
        foreach (var claimType in new[] { RealmRoles, Roles })
        {
            foreach (var claim in principal.FindAll(claimType))
            {
                if (ContainsCustomerRole(claim.Value))
                {
                    return true;
                }
            }
        }

        foreach (var claim in principal.FindAll(RealmAccess))
        {
            if (ContainsCustomerRole(claim.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsCustomerRole(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (string.Equals(value, CustomerRole, StringComparison.Ordinal))
        {
            return true;
        }

        // Keycloak bazı mapper'larda rolleri tek boşluklu string olarak da üretir.
        foreach (var role in value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(role, CustomerRole, StringComparison.Ordinal))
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

                return JsonContainsCustomerRole(document.RootElement);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return false;
    }

    private static bool JsonContainsCustomerRole(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                return element.EnumerateArray().Any(item => JsonContainsCustomerRole(item));

            case JsonValueKind.Object:
                if (element.TryGetProperty("roles", out var roles))
                {
                    return JsonContainsCustomerRole(roles);
                }

                return element.EnumerateObject().Any(property => JsonContainsCustomerRole(property.Value));

            case JsonValueKind.String:
                return string.Equals(element.GetString(), CustomerRole, StringComparison.Ordinal);

            default:
                return false;
        }
    }
}
