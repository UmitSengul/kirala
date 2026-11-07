namespace Kirala.Auth;

/// <summary>
/// D-P6C-3: Keycloak realm rolleri. <c>customer</c> insan kullanıcısı, <c>service</c> servis
/// hesabıdır; audience "hangi API", rol "ne tür çağıran" sorusunu ayırır.
/// P20-A (D-P25-2): <c>vendor</c> ekipman sahibi satıcıdır; yalnız kendi ürünlerini yönetir.
/// P20-B (D-P26-8): <c>admin</c> platform yönetimidir; Settlement sorguları yalnız admin'e açıktır.
/// </summary>
public static class AuthRoles
{
    public const string Customer = "customer";
    public const string Service = "service";
    public const string Vendor = "vendor";
    public const string Admin = "admin";
}
