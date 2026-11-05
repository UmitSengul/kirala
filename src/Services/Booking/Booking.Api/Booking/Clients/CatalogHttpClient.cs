using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Api.Booking.Ports;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// Gerçek Catalog istemcisi (P3-A2): <c>GET {Catalog:BaseUrl}/api/items/{id}</c> + <c>X-Market</c>.
/// <list type="bullet">
/// <item><c>404</c> → <c>null</c> (ürün bu pazarda yok; AC-14 aynen iletir).</item>
/// <item>5xx / ağ hatası / 3 sn timeout → <see cref="CatalogUnavailableException"/> (Booking 503).</item>
/// </list>
/// Zaman bütçesi D-P3-10: 3 sn; <see cref="HttpClient.Timeout"/> kayıtta ayarlanır.
/// </summary>
public sealed class CatalogHttpClient(HttpClient httpClient, ILogger<CatalogHttpClient> logger) : ICatalogClient
{
    public const string MarketHeader = "X-Market";

    public async Task<CatalogItem?> GetItemAsync(
        Guid itemId,
        string market,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/items/{itemId}");
        request.Headers.TryAddWithoutValidation(MarketHeader, market);

        HttpResponseMessage response;

        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "catalog time-out item={ItemId} market={Market}", itemId, market);
            throw new CatalogUnavailableException($"Catalog zaman aşımı: {itemId}", exception);
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "catalog erişilemedi item={ItemId} market={Market}", itemId, market);
            throw new CatalogUnavailableException($"Catalog erişilemedi: {itemId}", exception);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "catalog beklenmeyen durum item={ItemId} market={Market} status={Status}",
                    itemId,
                    market,
                    (int)response.StatusCode);
                throw new CatalogUnavailableException(
                    $"Catalog {(int)response.StatusCode} döndü: {itemId}");
            }

            CatalogItemResponse? item;

            try
            {
                item = await response.Content.ReadFromJsonAsync<CatalogItemResponse>(cancellationToken);
            }
            catch (Exception exception) when (exception is JsonException or NotSupportedException)
            {
                logger.LogWarning(exception, "catalog yanıtı okunamadı item={ItemId}", itemId);
                throw new CatalogUnavailableException($"Catalog yanıtı okunamadı: {itemId}", exception);
            }

            // Sözleşme alanları eksikse fiyat/vendor uydurma; 503'e düşür (ADR-0004 snapshot).
            if (item is null
                || item.Id == Guid.Empty
                || item.Price is null
                || string.IsNullOrWhiteSpace(item.Price.Currency))
            {
                logger.LogWarning("catalog yanıtı sözleşmeye uymuyor item={ItemId}", itemId);
                throw new CatalogUnavailableException($"Catalog yanıtı sözleşmeye uymuyor: {itemId}");
            }

            return new CatalogItem(
                item.Id,
                item.Title,
                new Money(item.Price.Amount, item.Price.Currency),
                item.VendorId);
        }
    }
}

/// <summary>Catalog detay ucunun tel biçimi (catalog.yaml rev 0.2.0 — <c>vendorId</c>).</summary>
internal sealed record CatalogItemResponse(Guid Id, string Title, CatalogMoneyResponse? Price, Guid VendorId);

internal sealed record CatalogMoneyResponse(decimal Amount, string Currency);
