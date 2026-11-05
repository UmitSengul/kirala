using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Search.Api.Backfill;
using Search.Api.Data;
using Search.Api.Metrics;
using Search.Tests.Infrastructure;

namespace Search.Tests;

/// <summary>P4-B / spec 0008 AC-10: açılışta Catalog REST backfill'i, pazar sayfalaması ve idempotency.</summary>
public class SearchBackfillTests
{
    [Fact]
    public async Task AC_10_backfill_bos_indeks()
    {
        var catalog = BuildCatalog();
        var expectedTotal = 105;

        await using var env = await SearchTestEnvironment.StartAsync(
            consumerEnabled: false,
            backfillOnStartup: true,
            catalogClient: catalog);

        await env.Metrics.WaitForAsync(
            SearchMetrics.BackfillItemsTotalName,
            expectedTotal,
            TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        var items = await db.Items
            .Find(FilterDefinition<SearchItemDocument>.Empty)
            .ToListAsync();

        Assert.Equal(expectedTotal, items.Count);
        Assert.Equal(2, items.Count(item => item.MarketId == "US"));
        Assert.Equal(101, items.Count(item => item.MarketId == "DE"));
        Assert.Equal(1, items.Count(item => item.MarketId == "TR"));
        Assert.Equal(1, items.Count(item => item.MarketId == "RU"));

        // Catalog REST zaman damgası döndürmüyor: backfill "bilinmeyen/en eski" kabul edilir ve
        // sonraki gerçek olaylar guard sayesinde kazanır.
        Assert.All(items, item => Assert.Equal(CatalogBackfillService.BackfillUpdatedAt, item.UpdatedAt));
        Assert.All(items, item => Assert.NotEqual(default, item.IndexedAt));

        // DE 101 ürün → 100'lük iki sayfa; diğer üç pazar birer sayfa.
        Assert.Equal(5, catalog.Requests.Count);
        Assert.Equal(
            new[] { ("US", 1), ("DE", 1), ("DE", 2), ("TR", 1), ("RU", 1) },
            catalog.Requests.Select(request => (request.Market, request.Page)).ToArray());
        Assert.All(catalog.Requests, request => Assert.Equal(100, request.PageSize));

        // Para Decimal128 olarak saklanır.
        var raw = await env.Mongo.Database
            .GetCollection<BsonDocument>("items")
            .Find(Builders<BsonDocument>.Filter.Eq("marketId", "TR"))
            .SingleAsync();
        Assert.Equal(BsonType.Decimal128, raw["price"]["amount"].BsonType);

        // "Tekrar açılış": items dolu olduğu için hiç istek atılmaz, çoğalma olmaz.
        var backfill = env.Factory.Services.GetRequiredService<CatalogBackfillService>();
        Assert.Equal(0, await backfill.RunIfEmptyAsync(CancellationToken.None));

        Assert.Equal(5, catalog.Requests.Count);
        Assert.Equal(expectedTotal, await db.Items.CountDocumentsAsync(
            FilterDefinition<SearchItemDocument>.Empty,
            cancellationToken: CancellationToken.None));
    }

    [Fact]
    public async Task AC_10_backfill_catalog_rest_istegi()
    {
        const string responseJson = """
            {
              "items": [
                {
                  "id": "11111111-1111-1111-1111-111111111101",
                  "title": "Kamera",
                  "vendorId": "aaaaaaaa-0000-0000-0000-000000000001",
                  "price": { "amount": 45.00, "currency": "EUR" },
                  "imageUrl": null
                }
              ],
              "page": 2,
              "pageSize": 100,
              "totalCount": 101
            }
            """;

        var handler = new RecordingHttpHandler(responseJson);
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://catalog.test"),
        };

        var client = new HttpCatalogClient(new FixedHttpClientFactory(httpClient));
        var page = await client.GetItemsAsync("DE", 2, 100, CancellationToken.None);

        Assert.NotNull(handler.Request);
        Assert.Equal("/api/items?page=2&pageSize=100", handler.Request!.RequestUri!.PathAndQuery);
        Assert.Equal("DE", Assert.Single(handler.Request.Headers.GetValues("X-Market")));
        Assert.Single(page.Items);
        Assert.Equal(101, page.TotalCount);
        Assert.Equal(45.00m, page.Items[0].Price.Amount);
        Assert.Equal("EUR", page.Items[0].Price.Currency);
    }

    [Fact]
    public async Task AC_10_yarim_backfill_indeks_bos_kalir()
    {
        var catalog = new FakeCatalogClient(new Dictionary<string, IReadOnlyList<CatalogItem>>
        {
            ["US"] = [FakeCatalogClient.Item(Guid.NewGuid(), "Camera", 50.00m, "USD")],
            ["DE"] = [FakeCatalogClient.Item(Guid.NewGuid(), "Kamera", 45.00m, "EUR")],
            ["TR"] = [FakeCatalogClient.Item(Guid.NewGuid(), "Kamera", 1500.00m, "TRY")],
            ["RU"] = [FakeCatalogClient.Item(Guid.NewGuid(), "Камера", 4500.00m, "RUB")],
        })
        {
            FailOnRequestNumber = 2,
        };

        await using var env = await SearchTestEnvironment.StartAsync(
            consumerEnabled: false,
            backfillOnStartup: false,
            catalogClient: catalog);

        var backfill = env.Factory.Services.GetRequiredService<CatalogBackfillService>();
        await Assert.ThrowsAsync<HttpRequestException>(
            () => backfill.RunIfEmptyAsync(CancellationToken.None));

        // İlk pazar okundu ama yazılmadı: sonraki açılış boş indekste yeniden deneyebilir.
        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        Assert.Equal(0L, await db.Items.CountDocumentsAsync(
            FilterDefinition<SearchItemDocument>.Empty,
            cancellationToken: CancellationToken.None));
        Assert.Equal(2, catalog.Requests.Count);
    }

    [Fact]
    public async Task AC_10_catalog_erisilemez_servis_ayakta()
    {
        var catalog = new FakeCatalogClient(new Dictionary<string, IReadOnlyList<CatalogItem>>())
        {
            Failure = new HttpRequestException("catalog down (test)"),
        };

        await using var env = await SearchTestEnvironment.StartAsync(
            consumerEnabled: false,
            backfillOnStartup: true,
            catalogClient: catalog);

        await catalog.FirstRequest.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var health = await env.Client.GetAsync("/health");
        health.EnsureSuccessStatusCode();

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        Assert.Equal(0L, await db.Items.CountDocumentsAsync(
            FilterDefinition<SearchItemDocument>.Empty,
            cancellationToken: CancellationToken.None));
    }

    private static FakeCatalogClient BuildCatalog()
    {
        var us = new[]
        {
            FakeCatalogClient.Item(Guid.Parse("22222222-2222-2222-2222-222222222201"), "Camera", 50.00m, "USD"),
            FakeCatalogClient.Item(Guid.Parse("22222222-2222-2222-2222-222222222202"), "Tent", 20.00m, "USD"),
        };

        var de = Enumerable.Range(1, 101)
            .Select(index => FakeCatalogClient.Item(
                Guid.Parse($"11111111-1111-1111-1111-{index:000000000000}"),
                $"DE item {index}",
                10.00m + index,
                "EUR"))
            .ToArray();

        var tr = new[]
        {
            FakeCatalogClient.Item(Guid.Parse("33333333-3333-3333-3333-333333333301"), "Kamera", 1500.00m, "TRY"),
        };

        var ru = new[]
        {
            FakeCatalogClient.Item(Guid.Parse("44444444-4444-4444-4444-444444444401"), "Камера", 4500.00m, "RUB"),
        };

        return new FakeCatalogClient(new Dictionary<string, IReadOnlyList<CatalogItem>>
        {
            ["US"] = us,
            ["DE"] = de,
            ["TR"] = tr,
            ["RU"] = ru,
        });
    }
}
