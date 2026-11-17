namespace Booking.Api.Auth.Client;

/// <summary>D-P6C-4: servis çağrıları için client-credentials token sağlayıcısı.</summary>
public interface IServiceTokenProvider
{
    /// <summary>
    /// <paramref name="clientName"/> istemcisinin access token'ını döner; süresi dolmadan
    /// yeniler. Token alınamazsa <see cref="ServiceTokenUnavailableException"/> fırlatır.
    /// </summary>
    Task<string> GetTokenAsync(string clientName, CancellationToken cancellationToken = default);
}

/// <summary>
/// D-P6C-5: token alınamadı (Keycloak down, yanlış secret, 5xx/timeout). Çağıran bunu
/// <c>payment.unavailable</c> 503'e eşler; token/secret mesaja yazılmaz.
/// </summary>
public sealed class ServiceTokenUnavailableException : HttpRequestException
{
    public ServiceTokenUnavailableException(string message)
        : base(message)
    {
    }

    public ServiceTokenUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
