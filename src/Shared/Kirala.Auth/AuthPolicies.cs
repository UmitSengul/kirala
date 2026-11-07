namespace Kirala.Auth;

/// <summary>
/// Yetkilendirme politikaları. <c>customer</c>: insan kullanıcı yazma uçları (AC-4);
/// <c>service</c>: servis hesabı çağrıları (D-P6C-3, AC-21/22);
/// <c>vendor</c>: satıcı ürün yönetimi (P20-A/D-P25-2).
/// </summary>
public static class AuthPolicies
{
    public const string Customer = "customer";
    public const string Service = "service";
    public const string Vendor = "vendor";
}
