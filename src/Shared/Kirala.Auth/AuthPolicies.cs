namespace Kirala.Auth;

/// <summary>
/// Yetkilendirme politikaları. <c>customer</c>: insan kullanıcı yazma uçları (AC-4);
/// <c>service</c>: servis hesabı çağrıları (D-P6C-3, AC-21/22);
/// <c>vendor</c>: satıcı ürün yönetimi (P20-A/D-P25-2);
/// <c>admin</c>: platform yönetimi (P20-B/D-P26-8, Settlement sorgu uçları).
/// </summary>
public static class AuthPolicies
{
    public const string Customer = "customer";
    public const string Service = "service";
    public const string Vendor = "vendor";
    public const string Admin = "admin";
}
