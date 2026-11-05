using System.Text;
using System.Text.Json;
using System.Net.Http.Headers;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// HTTP yüzeyi testlerinde başlık/gövde kurma ve RFC 7807 yanıtı okuma yardımcıları.
/// P6-A: kimlik <c>X-Customer-Id</c> yerine <c>Authorization: Bearer</c> ile taşınır; <c>customerId</c>
/// parametreleri test token'ının <c>sub</c> değeridir (yalnız kimlik kaynağı değişti).
/// </summary>
public static class BookingHttp
{
    public const string MarketHeader = "X-Market";
    public const string IdempotencyHeader = "Idempotency-Key";
    public const string AuthorizationHeader = "Authorization";

    public static HttpRequestMessage Create(
        string? market,
        string? customerId,
        string? idempotencyKey,
        string? body)
        => CreateWithToken(
            market,
            customerId is null ? null : TestTokens.Create(customerId),
            idempotencyKey,
            body);

    public static HttpRequestMessage CreateWithToken(
        string? market,
        string? accessToken,
        string? idempotencyKey,
        string? body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings");

        AddHeader(request, MarketHeader, market);
        AddBearer(request, accessToken);
        AddHeader(request, IdempotencyHeader, idempotencyKey);

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return request;
    }

    public static HttpRequestMessage Get(Guid bookingId, string? customerId)
        => GetWithToken(bookingId, customerId is null ? null : TestTokens.Create(customerId));

    public static HttpRequestMessage GetWithToken(Guid bookingId, string? accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/bookings/{bookingId}");
        AddBearer(request, accessToken);
        return request;
    }

    public static HttpRequestMessage Cancel(Guid bookingId, string? customerId)
        => CancelWithToken(bookingId, customerId is null ? null : TestTokens.Create(customerId));

    public static HttpRequestMessage CancelWithToken(Guid bookingId, string? accessToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/bookings/{bookingId}/cancel");
        AddBearer(request, accessToken);
        return request;
    }

    public static void AddBearer(HttpRequestMessage request, string? accessToken)
    {
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }
    }

    public static string CreateBody(Guid itemId, DateTimeOffset start, DateTimeOffset end)
        => JsonSerializer.Serialize(new { itemId, period = new { start, end } });

    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    public static string? Code(JsonDocument document)
        => document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;

    public static IReadOnlyList<string> ErrorFields(JsonDocument document)
        => document.RootElement.TryGetProperty("errors", out var errors)
            ? errors.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray()
            : [];

    public static string? Status(JsonDocument document)
        => document.RootElement.TryGetProperty("status", out var status) ? status.GetString() : null;

    public static Guid BookingId(JsonDocument document) => document.RootElement.GetProperty("id").GetGuid();

    public static string[] PropertyNames(JsonElement element)
        => element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();

    private static void AddHeader(HttpRequestMessage request, string name, string? value)
    {
        if (value is not null)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }
    }
}
