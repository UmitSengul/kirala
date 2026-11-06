using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Payment.Tests.Infrastructure;

/// <summary>Payment HTTP çağrıları ve problem gövdesi okuma yardımcıları.</summary>
public static class PaymentHttp
{
    public static Task<(HttpStatusCode Status, JsonElement Body)> AuthorizeAsync(
        HttpClient client,
        string? idempotencyKey,
        object body,
        string? simulation = null)
        => PostAsync(client, "/api/payments/authorize", body, idempotencyKey, simulation);

    public static Task<(HttpStatusCode Status, JsonElement Body)> CaptureAsync(
        HttpClient client,
        Guid paymentId,
        string? idempotencyKey,
        string? simulation = null)
        => PostAsync(client, $"/api/payments/{paymentId}/capture", body: null, idempotencyKey, simulation);

    public static Task<(HttpStatusCode Status, JsonElement Body)> VoidAsync(
        HttpClient client,
        Guid paymentId)
        => PostAsync(client, $"/api/payments/{paymentId}/void", body: null, idempotencyKey: null);

    public static Task<(HttpStatusCode Status, JsonElement Body)> RefundAsync(
        HttpClient client,
        Guid paymentId,
        string? idempotencyKey,
        object? body = null)
        => PostAsync(client, $"/api/payments/{paymentId}/refund", body, idempotencyKey);

    public static async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(
        HttpClient client,
        string path)
    {
        using var response = await client.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        return (response.StatusCode, document.RootElement.Clone());
    }

    public static async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(
        HttpClient client,
        string path,
        object? body,
        string? idempotencyKey,
        string? simulation = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        if (simulation is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Payment-Simulation", simulation);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        return (response.StatusCode, document.RootElement.Clone());
    }

    public static string Code(JsonElement body)
        => body.TryGetProperty("code", out var code) ? code.GetString() ?? string.Empty : string.Empty;

    public static string Status(JsonElement body)
        => body.TryGetProperty("status", out var status) ? status.GetString() ?? string.Empty : string.Empty;

    public static Guid Id(JsonElement body) => body.GetProperty("id").GetGuid();

    public static decimal Amount(JsonElement body)
        => body.GetProperty("amount").GetProperty("amount").GetDecimal();

    public static string Currency(JsonElement body)
        => body.GetProperty("amount").GetProperty("currency").GetString() ?? string.Empty;

    public static decimal RefundedAmount(JsonElement body)
        => body.GetProperty("refundedAmount").GetProperty("amount").GetDecimal();

    public static string[] Names(JsonElement element)
        => element.EnumerateObject()
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
}
