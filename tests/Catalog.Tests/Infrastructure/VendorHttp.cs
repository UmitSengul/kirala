using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Catalog.Tests.Infrastructure;

/// <summary>P20-A satıcı testlerinin ortak HTTP yardımcıları.</summary>
public static class VendorHttp
{
    public const string MarketHeader = "X-Market";
    public const string ItemsPath = "/api/vendor/items";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static HttpRequestMessage Request(
        HttpMethod method,
        string path,
        string? market,
        string? token = null,
        string? body = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (market is not null)
        {
            request.Headers.TryAddWithoutValidation(MarketHeader, market);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return request;
    }

    /// <summary>Gövdeyi üretir; <paramref name="amount"/> kültürden bağımsız ondalık metindir.</summary>
    public static string ItemJson(
        string title,
        string amount,
        string currency = "EUR",
        string? imageUrl = null)
    {
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["title"] = title,
            ["amount"] = decimal.Parse(amount, CultureInfo.InvariantCulture),
            ["currency"] = currency,
        };

        if (imageUrl is not null)
        {
            payload["imageUrl"] = imageUrl;
        }

        return JsonSerializer.Serialize(payload, SerializerOptions);
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public static void AssertFieldError(JsonElement root, string field)
    {
        var errors = root.GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out var messages), $"errors.{field} eksik");
        Assert.NotEmpty(messages.EnumerateArray());
    }

    public static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpClient client,
        HttpRequestMessage request,
        bool readBody = true)
    {
        using var response = await client.SendAsync(request);
        var body = readBody ? await ReadJsonAsync(response) : default;
        return (response.StatusCode, body);
    }
}
