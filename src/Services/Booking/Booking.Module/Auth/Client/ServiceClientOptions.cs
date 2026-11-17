using Microsoft.Extensions.Configuration;

namespace Booking.Api.Auth.Client;

/// <summary>
/// D-P6C-4: <c>Auth:ServiceClients:&lt;Name&gt;</c> — client-credentials istemci ayarları.
/// <c>Scope</c> boş olabilir; diğer alanlar <c>Payments:Mode=real</c> iken zorunludur.
/// </summary>
public sealed class ServiceClientOptions
{
    public const string SectionName = "Auth:ServiceClients";

    public string ClientId { get; init; } = string.Empty;

    public string ClientSecret { get; init; } = string.Empty;

    public string TokenUrl { get; init; } = string.Empty;

    public string? Scope { get; init; }

    public bool IsComplete
        => !string.IsNullOrWhiteSpace(ClientId)
            && !string.IsNullOrWhiteSpace(ClientSecret)
            && Uri.TryCreate(TokenUrl, UriKind.Absolute, out _);

    public static ServiceClientOptions Read(IConfiguration configuration, string clientName)
    {
        var section = configuration.GetSection($"{SectionName}:{clientName}");
        var scope = section["Scope"]?.Trim();

        return new ServiceClientOptions
        {
            ClientId = section["ClientId"]?.Trim() ?? string.Empty,
            ClientSecret = section["ClientSecret"] ?? string.Empty,
            TokenUrl = section["TokenUrl"]?.Trim() ?? string.Empty,
            Scope = string.IsNullOrEmpty(scope) ? null : scope,
        };
    }

    /// <summary>
    /// Startup doğrulaması: eksik/geçersiz alan varsa host'u durdurur. Yalnız
    /// <c>Payments:Mode=real</c> iken çağrılır (diğer modlarda token istemcisi kullanılmaz).
    /// Hata mesajı secret değerini taşımaz.
    /// </summary>
    public static ServiceClientOptions ReadRequired(IConfiguration configuration, string clientName)
    {
        var options = Read(configuration, clientName);
        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            missing.Add("ClientId");
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            missing.Add("ClientSecret");
        }

        if (!Uri.TryCreate(options.TokenUrl, UriKind.Absolute, out _))
        {
            missing.Add("TokenUrl");
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{clientName} eksik veya geçersiz alanlar: {string.Join(", ", missing)}. "
                + "Payments:Mode=real için istemci kimliği, secret (env) ve token adresi zorunludur.");
        }

        return options;
    }
}
