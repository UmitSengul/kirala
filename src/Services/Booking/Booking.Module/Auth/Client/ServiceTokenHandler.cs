using System.Net.Http.Headers;

namespace Booking.Api.Auth.Client;

/// <summary>
/// D-P6C-5: her giden istekte <c>Authorization: Bearer &lt;token&gt;</c> ekler. İstekte zaten
/// bir Authorization başlığı varsa <b>üzerine yazmaz</b> (çağıran bilinçli olarak taşıyabilir).
/// </summary>
public sealed class ServiceTokenHandler(IServiceTokenProvider tokenProvider, string clientName)
    : DelegatingHandler
{
    public const string DefaultClientName = "Payment";

    public ServiceTokenHandler(IServiceTokenProvider tokenProvider)
        : this(tokenProvider, DefaultClientName)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null)
        {
            var token = await tokenProvider
                .GetTokenAsync(clientName, cancellationToken)
                .ConfigureAwait(false);

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
