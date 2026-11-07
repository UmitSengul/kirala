namespace Kirala.Auth;

/// <summary>
/// D-P6C-3: Keycloak realm rolleri. <c>customer</c> insan kullanıcısı, <c>service</c> servis
/// hesabıdır; audience "hangi API", rol "ne tür çağıran" sorusunu ayırır.
/// P20-A (D-P25-2): <c>vendor</c> ekipman sahibi satıcıdır; yalnız kendi ürünlerini yönetir.
/// </summary>
public static class AuthRoles
{
    public const string Customer = "customer";
    public const string Service = "service";
    public const string Vendor = "vendor";
}
