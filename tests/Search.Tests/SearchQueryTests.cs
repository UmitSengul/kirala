using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using Search.Api;
using Search.Api.Data;
using Search.Tests.Infrastructure;

namespace Search.Tests;

/// <summary>
/// P4-C / spec 0008 AC-11…AC-14: arama API'si. Gerçek MongoDB (P4-B altyapısı), in-process
/// TestServer; tüketici kapalı (bu dilim yalnız okuma yüzeyini sınar).
/// </summary>
public class SearchQueryTests
{
    private static readonly Guid VendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private static readonly Guid UsCameraId = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid DeSonyId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid DeCanonId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid DeKitchenId = Guid.Parse("11111111-1111-1111-1111-111111111103");
    private static readonly Guid TrTripodId = Guid.Parse("33333333-3333-3333-3333-333333333301");

    private static readonly DateTimeOffset UsCameraUpdatedAt = new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DeSonyUpdatedAt = new(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DeCanonUpdatedAt = new(2026, 1, 3, 11, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DeKitchenUpdatedAt = new(2026, 1, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset TrTripodUpdatedAt = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // ISO-8601: hem "Z" hem "+00:00" kabul; sözleşme format date-time.
    private static readonly string Iso8601Pattern =
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$";

    [Fact]
    public async Task AC_11_metin_aramasi()
    {
        await using var env = await StartAsync(SeedItems());

        using var response = await GetAsync(
            env.Client,
            "/api/search/items?q=Kamera&page=1&pageSize=20",
            "DE");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        var payload = JsonSerializer.Deserialize<ItemsResponse>(body, JsonOptions)!;

        Assert.Equal(2L, payload.TotalCount);
        Assert.Equal(1, payload.Page);
        Assert.Equal(20, payload.PageSize);
        Assert.Equal(
            new[] { "Kamera Canon", "Kamera Sony" },
            payload.Items.Select(item => item.Title).ToArray());
        Assert.All(payload.Items, item => Assert.Equal("DE", item.MarketId));

        var canonical = payload.Items[0];
        Assert.Equal(DeCanonId, canonical.Id);
        Assert.Equal(VendorId, canonical.VendorId);
        Assert.Equal(99.99m, canonical.Price.Amount);
        Assert.Equal("EUR", canonical.Price.Currency);
        Assert.Equal(DeCanonUpdatedAt, canonical.UpdatedAt);
        Assert.Equal(DeCanonUpdatedAt.AddHours(1), canonical.IndexedAt);
        Assert.Equal("/items/de-canon.jpg", canonical.ImageUrl);

        // Para JSON'da number ve tam ondalık; tarihler ISO-8601 string.
        using var document = JsonDocument.Parse(body);
        var first = document.RootElement.GetProperty("items")[0];
        var amount = first.GetProperty("price").GetProperty("amount");
        Assert.Equal(JsonValueKind.Number, amount.ValueKind);
        Assert.Equal(99.99m, amount.GetDecimal());

        var updatedAt = first.GetProperty("updatedAt").GetString()!;
        Assert.Matches(Iso8601Pattern, updatedAt);
        Assert.Equal(
            DeCanonUpdatedAt,
            DateTimeOffset.Parse(updatedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));

        var indexedAt = first.GetProperty("indexedAt").GetString()!;
        Assert.Matches(Iso8601Pattern, indexedAt);

        // AC-11: metin eşleşmeyen pazar dışı ürün sonuca girmez.
        Assert.DoesNotContain(payload.Items, item => item.Id == UsCameraId);
    }

    [Fact]
    public async Task AC_12_pazar_filtresi()
    {
        await using var env = await StartAsync(SeedItems());

        // DE'de aynı metin: yalnız DE ürünleri; US'in "Kamera Pro"su dönmez.
        using var deResponse = await GetAsync(env.Client, "/api/search/items?q=Kamera", "DE");
        var de = await ReadItemsAsync(deResponse);
        Assert.Equal(2L, de.TotalCount);
        Assert.All(de.Items, item => Assert.Equal("DE", item.MarketId));
        Assert.DoesNotContain(de.Items, item => item.Id == UsCameraId);

        // US'te aynı metin: yalnız US ürünü.
        using var usResponse = await GetAsync(env.Client, "/api/search/items?q=Kamera", "US");
        var us = await ReadItemsAsync(usResponse);
        Assert.Equal(1L, us.TotalCount);
        Assert.Equal(UsCameraId, Assert.Single(us.Items).Id);
        Assert.All(us.Items, item => Assert.Equal("US", item.MarketId));

        // "us" (küçük harf) geçerli pazardır; aynı sonucu verir.
        using var lowercaseResponse = await GetAsync(env.Client, "/api/search/items?q=Kamera", "us");
        Assert.Equal(1L, (await ReadItemsAsync(lowercaseResponse)).TotalCount);
    }

    [Fact]
    public async Task AC_12_pazar_filtresi_q_bos_pazarin_tumu()
    {
        await using var env = await StartAsync(SeedItems());

        // q verilmez ve q= boş: pazarın tümü, updatedAt azalan (D-P4-8 / AC-12).
        foreach (var path in new[] { "/api/search/items", "/api/search/items?q=" })
        {
            using var response = await GetAsync(env.Client, path, "DE");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var payload = await ReadItemsAsync(response);

            Assert.Equal(3L, payload.TotalCount);
            Assert.Equal(
                new[] { DeKitchenId, DeCanonId, DeSonyId },
                payload.Items.Select(item => item.Id).ToArray());
            Assert.All(payload.Items, item => Assert.Equal("DE", item.MarketId));

            // imageUrl null olan doküman da sözleşmedeki gibi null döner.
            Assert.Null(payload.Items.Single(item => item.Id == DeSonyId).ImageUrl);
        }
    }

    [Fact]
    public async Task AC_13_sinir_degerler()
    {
        await using var env = await StartAsync(SeedItems());
        var client = env.Client;
        const string itemsPath = "/api/search/items";

        // X-Market: yok, boş, "GB"; "us" geçerli (normalize edilir).
        await AssertProblemAsync(
            await GetAsync(client, itemsPath, market: null),
            StatusCodes.Status400BadRequest,
            "market.invalid",
            "market");
        await AssertProblemAsync(
            await GetAsync(client, itemsPath, market: string.Empty),
            StatusCodes.Status400BadRequest,
            "market.invalid",
            "market");
        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?q=Kamera", market: "GB"),
            StatusCodes.Status400BadRequest,
            "market.invalid",
            "market");

        // page: 0, 1, -1, abc, 999, int.MaxValue
        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?page=0", "DE"),
            StatusCodes.Status400BadRequest,
            "request.invalid",
            "page");

        var firstPage = await ReadItemsAsync(await GetAsync(client, itemsPath + "?page=1&pageSize=1", "DE"));
        Assert.Equal(1, firstPage.Page);

        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?page=-1", "DE"),
            StatusCodes.Status400BadRequest,
            "request.invalid",
            "page");
        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?page=abc", "DE"),
            StatusCodes.Status400BadRequest,
            "request.invalid",
            "page");

        var beyond = await ReadItemsAsync(await GetAsync(client, itemsPath + "?page=999", "DE"));
        Assert.Equal(999, beyond.Page);
        Assert.Equal(3L, beyond.TotalCount);
        Assert.Empty(beyond.Items);

        var maxPage = await ReadItemsAsync(
            await GetAsync(client, itemsPath + "?page=2147483647", "DE"));
        Assert.Empty(maxPage.Items);

        // pageSize: 0, 1, 50, 51
        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?pageSize=0", "DE"),
            StatusCodes.Status400BadRequest,
            "request.invalid",
            "pageSize");

        var one = await ReadItemsAsync(await GetAsync(client, itemsPath + "?pageSize=1", "DE"));
        Assert.Equal(1, one.PageSize);
        Assert.Single(one.Items);
        Assert.Equal(3L, one.TotalCount);

        var fifty = await ReadItemsAsync(await GetAsync(client, itemsPath + "?pageSize=50", "DE"));
        Assert.Equal(50, fifty.PageSize);
        Assert.Equal(3, fifty.Items.Count);

        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?pageSize=51", "DE"),
            StatusCodes.Status400BadRequest,
            "request.invalid",
            "pageSize");

        // q: 100 karakter geçerli, 101 karakter reddedilir; Türkçe/umlaut eşleşir.
        var hundred = new string('a', 100);
        using var hundredResponse = await GetAsync(client, itemsPath + "?q=" + hundred, "DE");
        Assert.Equal(HttpStatusCode.OK, hundredResponse.StatusCode);
        Assert.Empty((await ReadItemsAsync(hundredResponse)).Items);

        var hundredOne = new string('a', 101);
        await AssertProblemAsync(
            await GetAsync(client, itemsPath + "?q=" + hundredOne, "DE"),
            StatusCodes.Status400BadRequest,
            "request.invalid",
            "q");

        var umlaut = await ReadItemsAsync(
            await GetAsync(client, itemsPath + "?q=" + Uri.EscapeDataString("Küche"), "DE"));
        Assert.Equal(1L, umlaut.TotalCount);
        Assert.Equal(DeKitchenId, Assert.Single(umlaut.Items).Id);
    }

    [Fact]
    public async Task AC_14_detay_404()
    {
        await using var env = await StartAsync(SeedItems());
        var client = env.Client;

        // Kendi pazarında 200: sözleşmedeki alanlar dolu.
        using var ownResponse = await GetAsync(client, $"/api/search/items/{DeCanonId}", "DE");
        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        var own = JsonSerializer.Deserialize<ItemDto>(
            await ownResponse.Content.ReadAsStringAsync(),
            JsonOptions)!;

        Assert.Equal(DeCanonId, own.Id);
        Assert.Equal("DE", own.MarketId);
        Assert.Equal("Kamera Canon", own.Title);
        Assert.Equal(VendorId, own.VendorId);
        Assert.Equal(99.99m, own.Price.Amount);
        Assert.Equal("EUR", own.Price.Currency);
        Assert.Equal(DeCanonUpdatedAt, own.UpdatedAt);
        Assert.Equal(DeCanonUpdatedAt.AddHours(1), own.IndexedAt);

        // Olmayan ürün → 404.
        await AssertProblemAsync(
            await GetAsync(client, $"/api/search/items/{Guid.NewGuid()}", "DE"),
            StatusCodes.Status404NotFound,
            "item.not_found",
            detailKey: null);

        // Başka pazarın ürünü → 404 (varlık sızdırmaz).
        await AssertProblemAsync(
            await GetAsync(client, $"/api/search/items/{UsCameraId}", "DE"),
            StatusCodes.Status404NotFound,
            "item.not_found",
            detailKey: null);

        // Geçersiz kimlik → 404.
        await AssertProblemAsync(
            await GetAsync(client, "/api/search/items/not-a-guid", "DE"),
            StatusCodes.Status404NotFound,
            "item.not_found",
            detailKey: null);

        // X-Market yok → 400 market.invalid (sözleşme: zorunlu başlık).
        await AssertProblemAsync(
            await GetAsync(client, $"/api/search/items/{DeCanonId}", market: null),
            StatusCodes.Status400BadRequest,
            "market.invalid",
            "market");
    }

    private static SearchItemDocument[] SeedItems() =>
    [
        Item(UsCameraId, "US", "Kamera Pro", 50.00m, "USD", UsCameraUpdatedAt, "/items/us-camera.jpg"),
        Item(DeSonyId, "DE", "Kamera Sony", 45.50m, "EUR", DeSonyUpdatedAt),
        Item(DeCanonId, "DE", "Kamera Canon", 99.99m, "EUR", DeCanonUpdatedAt, "/items/de-canon.jpg"),
        Item(DeKitchenId, "DE", "Küche Kochfeld", 120.00m, "EUR", DeKitchenUpdatedAt, "/items/de-kitchen.jpg"),
        Item(TrTripodId, "TR", "Kamera Tripod", 1500.00m, "TRY", TrTripodUpdatedAt, "/items/tr-tripod.jpg"),
    ];

    private static SearchItemDocument Item(
        Guid id,
        string market,
        string title,
        decimal amount,
        string currency,
        DateTimeOffset updatedAt,
        string? imageUrl = null) =>
        new()
        {
            Id = id,
            MarketId = market,
            Title = title,
            VendorId = VendorId,
            Price = new SearchPriceDocument
            {
                Amount = new Decimal128(amount),
                Currency = currency,
            },
            ImageUrl = imageUrl,
            UpdatedAt = updatedAt,
            IndexedAt = updatedAt.AddHours(1),
        };

    /// <summary>
    /// Host'u açar, indeks kurulumunu (gerçek açılış yolu) bekler ve dokümanları yazar. İndeks
    /// kurulumu beklenmezse <c>$text</c> sorgusu yarışa girer; bekleme deterministiktir.
    /// </summary>
    private static async Task<SearchTestEnvironment> StartAsync(params SearchItemDocument[] items)
    {
        var env = await SearchTestEnvironment.StartAsync(consumerEnabled: false);

        var initializer = env.Factory.Services
            .GetServices<IHostedService>()
            .OfType<SearchIndexInitializer>()
            .Single();
        var executeTask = initializer.ExecuteTask
            ?? throw new InvalidOperationException("Indeks kurulumu baslamadi (SearchIndexInitializer).");
        await executeTask;

        await env.Factory.Services
            .GetRequiredService<ItemIndexStore>()
            .UpsertManyAsync(items, CancellationToken.None);

        return env;
    }

    private static async Task<HttpResponseMessage> GetAsync(
        HttpClient client,
        string pathAndQuery,
        string? market)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);

        if (market is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Market", market);
        }

        return await client.SendAsync(request);
    }

    private static async Task<ItemsResponse> ReadItemsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<ItemsResponse>(body, JsonOptions)
            ?? throw new InvalidOperationException("Yanıt gövdesi boş.");
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        int status,
        string code,
        string? detailKey)
    {
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal(code, root.GetProperty("code").GetString());
        Assert.Equal(status, root.GetProperty("status").GetInt32());

        if (detailKey is null)
        {
            return;
        }

        Assert.True(
            root.TryGetProperty("details", out var details),
            $"Problem yanıtında details yok: {body}");
        Assert.True(
            details.TryGetProperty(detailKey, out _),
            $"details.{detailKey} yok: {body}");
    }

    private sealed record ItemsResponse(
        IReadOnlyList<ItemDto> Items,
        int Page,
        int PageSize,
        long TotalCount);

    private sealed record ItemDto(
        Guid Id,
        string MarketId,
        string Title,
        Guid VendorId,
        PriceDto Price,
        string? ImageUrl,
        DateTimeOffset UpdatedAt,
        DateTimeOffset IndexedAt);

    private sealed record PriceDto(decimal Amount, string Currency);
}
