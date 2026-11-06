namespace Kirala.Auth;

/// <summary>
/// D-P6C-3: Keycloak realm rolleri. <c>customer</c> insan kullanıcısı, <c>service</c> servis
/// hesabıdır; audience "hangi API", rol "ne tür çağıran" sorusunu ayırır.
/// </summary>
public static class AuthRoles
{
    public const string Customer = "customer";
    public const string Service = "service";
}
