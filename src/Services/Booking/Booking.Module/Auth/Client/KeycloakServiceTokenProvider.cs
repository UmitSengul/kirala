using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Auth.Client;

/// <summary>
/// D-P6C-4: Keycloak <c>client_credentials</c> token istemcisi (yeni NuGet yok; HttpClient +
/// <c>System.Text.Json</c>). Token <c>expires_in</c> ile cache'lenir; <b>exp - 60 sn</b>'de yenilenir.
/// Eşzamanlı çağrılar <see cref="SemaphoreSlim"/> ile <b>tek</b> fetch paylaşır; hata cache'lenmez.
/// <see cref="TimeProvider"/> enjekte edilir; token/secret loglanmaz.
/// </summary>
public sealed class KeycloakServiceTokenProvider : IServiceTokenProvider
{
    public const string HttpClientName = "keycloak-token";

    /// <summary>D-P6C-4: yenileme marjı; açık token'ın son 60 saniyesi kullanılmaz.</summary>
    public static readonly TimeSpan RefreshMargin = TimeSpan.FromSeconds(60);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<KeycloakServiceTokenProvider> _logger;

    private readonly ConcurrentDictionary<string, CachedToken> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);

    public KeycloakServiceTokenProvider(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<KeycloakServiceTokenProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<string> GetTokenAsync(string clientName, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();

        if (_tokens.TryGetValue(clientName, out var cached) && now < cached.RefreshAt)
        {
            return cached.Token;
        }

        var gate = _gates.GetOrAdd(clientName, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // Tek uçuş: bekleyenlerin her biri sırayla burada bakınca ilk fetch'in sonucunu görür.
            now = _timeProvider.GetUtcNow();

            if (_tokens.TryGetValue(clientName, out cached) && now < cached.RefreshAt)
            {
                return cached.Token;
            }

            var fresh = await FetchAsync(clientName, cancellationToken).ConfigureAwait(false);
            _tokens[clientName] = fresh;

            return fresh.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<CachedToken> FetchAsync(string clientName, CancellationToken cancellationToken)
    {
        var options = ServiceClientOptions.Read(_configuration, clientName);

        if (!options.IsComplete)
        {
            _logger.LogWarning("auth.service_client_missing client={Client}", clientName);
            throw new ServiceTokenUnavailableException(
                $"Servis istemcisi yapılandırılmamış: {clientName}");
        }

        var form = new List<KeyValuePair<string, string>>(4)
        {
            new("grant_type", "client_credentials"),
            new("client_id", options.ClientId),
            new("client_secret", options.ClientSecret),
        };

        if (options.Scope is not null)
        {
            form.Add(new KeyValuePair<string, string>("scope", options.Scope));
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, options.TokenUrl)
        {
            Content = new FormUrlEncodedContent(form),
        };

        var client = _httpClientFactory.CreateClient(HttpClientName);
        HttpResponseMessage response;

        try
        {
            response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("auth.token_endpoint_timeout client={Client}", clientName);
            throw new ServiceTokenUnavailableException(
                $"Token endpoint zaman aşımı: {clientName}", exception);
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(
                "auth.token_endpoint_unreachable client={Client}", clientName);
            throw new ServiceTokenUnavailableException(
                $"Token endpoint erişilemedi: {clientName}", exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "auth.token_endpoint_status client={Client} status={Status}",
                    clientName,
                    (int)response.StatusCode);
                throw new ServiceTokenUnavailableException(
                    $"Token endpoint {(int)response.StatusCode} döndü: {clientName}");
            }

            string? token;
            int expiresIn;

            try
            {
                await using var stream = await response.Content
                    .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var document = await JsonDocument
                    .ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

                token = document.RootElement.TryGetProperty("access_token", out var tokenElement)
                    ? tokenElement.GetString()
                    : null;

                expiresIn = document.RootElement.TryGetProperty("expires_in", out var expiresElement)
                    && expiresElement.TryGetInt32(out var seconds)
                        ? seconds
                        : 0;
            }
            catch (JsonException exception)
            {
                _logger.LogWarning("auth.token_endpoint_invalid_json client={Client}", clientName);
                throw new ServiceTokenUnavailableException(
                    $"Token yanıtı okunamadı: {clientName}", exception);
            }

            if (string.IsNullOrWhiteSpace(token) || expiresIn <= 0)
            {
                _logger.LogWarning("auth.token_endpoint_invalid_response client={Client}", clientName);
                throw new ServiceTokenUnavailableException(
                    $"Token yanıtı eksik (access_token/expires_in): {clientName}");
            }

            var now = _timeProvider.GetUtcNow();

            return new CachedToken(token, now.AddSeconds(expiresIn));
        }
    }

    private sealed record CachedToken(string Token, DateTimeOffset ExpiresAt)
    {
        public DateTimeOffset RefreshAt => ExpiresAt - RefreshMargin;
    }
}
