using Microsoft.Extensions.Options;
using MongoDB.Bson;
using Search.Api.Configuration;
using Search.Api.Data;
using Search.Api.Metrics;

namespace Search.Api.Backfill;

/// <summary>
/// D-P4-7: indeks boşken dört pazarı Catalog REST'ten sayfalı çeker ve idempotent upsert eder.
/// İkinci açılışta <c>items</c> dolu olduğu için hiç istek atılmaz.
/// </summary>
public sealed class CatalogBackfillService(
    ItemIndexStore store,
    ICatalogClient catalog,
    SearchMetrics metrics,
    IOptions<SearchOptions> options,
    TimeProvider timeProvider,
    ILogger<CatalogBackfillService> logger)
{
    private static readonly string[] Markets = ["US", "DE", "TR", "RU"];

    /// <summary>
    /// Catalog REST sözleşmesi (<c>ItemsEndpoints</c>) <c>createdAt</c>/<c>updatedAt</c> döndürmüyor.
    /// Plan "updatedAt = created_at kabul edilir" diyor; REST'te bu alan olmadığı için en eski
    /// değer kullanılır: backfill anlık görüntüsü kaynak zamanı bilinmeyen bir veridir ve sonraki
    /// gerçek olaylar (guard sayesinde) her zaman kazanır.
    /// </summary>
    public static readonly DateTimeOffset BackfillUpdatedAt = DateTimeOffset.MinValue;

    public async Task<int> RunIfEmptyAsync(CancellationToken cancellationToken)
    {
        var existing = await store.CountItemsAsync(cancellationToken);
        if (existing > 0)
        {
            logger.LogInformation("search.backfill.skipped existing={Count}", existing);
            return 0;
        }

        var pageSize = Math.Clamp(options.Value.BackfillPageSize, 1, 100);

        // Önce tüm sayfaları topla, sonra yaz: Catalog yarıda erişilemezse indeks boş kalır ve
        // bir sonraki açılış yeniden dener (D-P4-7). Kısmi yazım "items boş değil" yanılgısı
        // yaratıp backfill'i kalıcı olarak atlatırdı.
        var collected = new List<SearchItemDocument>();

        foreach (var market in Markets)
        {
            var page = 1;

            while (true)
            {
                var result = await catalog.GetItemsAsync(market, page, pageSize, cancellationToken);
                var items = result.Items
                    ?? throw new InvalidOperationException(
                        $"Catalog backfill returned no items array: market={market} page={page}.");

                var indexedAt = timeProvider.GetUtcNow();
                collected.AddRange(items.Select(item => ToDocument(market, item, indexedAt)));

                logger.LogInformation(
                    "search.backfill.page market={Market} page={Page} items={Count} totalCount={TotalCount}",
                    market,
                    page,
                    items.Count,
                    result.TotalCount);

                if (items.Count == 0 || (long)page * pageSize >= result.TotalCount)
                {
                    break;
                }

                page++;
            }
        }

        foreach (var chunk in collected.Chunk(500))
        {
            await store.UpsertManyAsync(chunk, cancellationToken);
        }

        var total = collected.Count;
        metrics.RecordBackfill(total);
        logger.LogInformation("search.backfill.completed items={Count}", total);
        return total;
    }

    private static SearchItemDocument ToDocument(
        string market,
        CatalogItem item,
        DateTimeOffset indexedAt) =>
        new()
        {
            Id = item.Id,
            MarketId = market,
            Title = item.Title,
            VendorId = item.VendorId,
            Price = new SearchPriceDocument
            {
                Amount = new Decimal128(item.Price.Amount),
                Currency = item.Price.Currency,
            },
            ImageUrl = item.ImageUrl,
            UpdatedAt = BackfillUpdatedAt,
            IndexedAt = indexedAt,
        };
}
