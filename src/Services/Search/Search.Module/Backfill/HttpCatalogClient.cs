using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Search.Api.Backfill;

/// <summary>
/// D-P4-7: <c>GET {Catalog__BaseUrl}/api/items?page=N&amp;pageSize=100</c> + <c>X-Market</c>.
/// Catalog sözleşmesi (<c>ItemsEndpoints</c>) yalnız liste alanlarını döner.
/// </summary>
public sealed class HttpCatalogClient(IHttpClientFactory httpClientFactory) : ICatalogClient
{
    public const string HttpClientName = "catalog";

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<CatalogItemsPage> GetItemsAsync(
        string market,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        var path = string.Create(
            CultureInfo.InvariantCulture,
            $"/api/items?page={page}&pageSize={pageSize}");

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("X-Market", market);

        using var response = await client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Catalog backfill request failed: market={market} page={page} status={(int)response.StatusCode}.");
        }

        var result = await response.Content.ReadFromJsonAsync<CatalogItemsPage>(
            SerializerOptions,
            cancellationToken);

        return result
            ?? throw new InvalidOperationException(
                $"Catalog backfill returned an empty payload: market={market} page={page}.");
    }
}
