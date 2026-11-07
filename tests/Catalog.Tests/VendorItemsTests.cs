using System.Net;
using System.Text.Json;
using Catalog.Api.Outbox;
using Catalog.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Tests;

/// <summary>
/// P20-A / AC-3, AC-6, AC-7, AC-8(liste): oluşturma, güncelleme, yumuşak silme, outbox olayları ve
/// satıcı listesi. Olay zarfları <c>docs/contracts/events/*.v1.json</c> alan kümesiyle doğrulanır.
/// </summary>
public class VendorItemsTests : IClassFixture<VendorFixture>
{
    private static readonly Guid DemoVendorId =
        Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private readonly VendorFixture _fixture;

    public VendorItemsTests(VendorFixture fixture) => _fixture = fixture;

    private static string VendorToken(Guid vendorId) =>
        TestTokens.CreateWithRoles(vendorId.ToString(), "vendor");

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpMethod method,
        string path,
        string market,
        Guid vendorId,
        string? body = null)
    {
        using var request = VendorHttp.Request(method, path, market, VendorToken(vendorId), body);
        using var response = await _fixture.Client.SendAsync(request);

        if (response.StatusCode == HttpStatusCode.NoContent)
        {
            return (response.StatusCode, default);
        }

        return (response.StatusCode, await VendorHttp.ReadJsonAsync(response));
    }

    private async Task<Guid> CreateItemAsync(
        Guid vendorId,
        string market,
        string title = "Satıcı Ürünü",
        string amount = "45.00",
        string currency = "EUR",
        string? imageUrl = "/items/de-camera.jpg")
    {
        var (status, body) = await SendAsync(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            market,
            vendorId,
            VendorHttp.ItemJson(title, amount, currency, imageUrl));

        Assert.Equal(HttpStatusCode.Created, status);
        return body.GetProperty("id").GetGuid();
    }

    private static string[] PropertyNames(JsonElement element) =>
        element.EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    private static Guid PayloadItemId(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.GetProperty("payload").GetProperty("itemId").GetGuid();
    }

    private static void AssertUpsertedEnvelope(
        CatalogOutboxMessage message,
        Guid itemId,
        Guid vendorId,
        string market,
        string title,
        decimal amount,
        string currency,
        DateTimeOffset updatedAt)
    {
        Assert.Equal("item.upserted", message.Type);

        using var document = JsonDocument.Parse(message.Payload);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "eventId", "occurredAt", "payload", "producer", "schemaVersion", "traceId", "type" },
            PropertyNames(root));
        Assert.Equal(message.Id, root.GetProperty("eventId").GetGuid());
        Assert.Equal("item.upserted", root.GetProperty("type").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("catalog", root.GetProperty("producer").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));

        var payload = root.GetProperty("payload");
        Assert.Equal(
            new[] { "imageUrl", "itemId", "marketId", "price", "title", "updatedAt", "vendorId" },
            PropertyNames(payload));
        Assert.Equal(itemId, payload.GetProperty("itemId").GetGuid());
        Assert.Equal(market, payload.GetProperty("marketId").GetString());
        Assert.Equal(title, payload.GetProperty("title").GetString());
        Assert.Equal(vendorId, payload.GetProperty("vendorId").GetGuid());
        Assert.Equal(amount, payload.GetProperty("price").GetProperty("amount").GetDecimal());
        Assert.Equal(currency, payload.GetProperty("price").GetProperty("currency").GetString());
        Assert.Equal(updatedAt, payload.GetProperty("updatedAt").GetDateTimeOffset());
    }

    private static void AssertDeletedEnvelope(
        CatalogOutboxMessage message,
        Guid itemId,
        Guid vendorId,
        string market,
        DateTimeOffset deletedAt)
    {
        Assert.Equal("item.deleted", message.Type);

        using var document = JsonDocument.Parse(message.Payload);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "eventId", "occurredAt", "payload", "producer", "schemaVersion", "traceId", "type" },
            PropertyNames(root));
        Assert.Equal(message.Id, root.GetProperty("eventId").GetGuid());
        Assert.Equal("item.deleted", root.GetProperty("type").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("catalog", root.GetProperty("producer").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));

        var payload = root.GetProperty("payload");
        Assert.Equal(
            new[] { "deletedAt", "itemId", "marketId", "vendorId" },
            PropertyNames(payload));
        Assert.Equal(itemId, payload.GetProperty("itemId").GetGuid());
        Assert.Equal(market, payload.GetProperty("marketId").GetString());
        Assert.Equal(vendorId, payload.GetProperty("vendorId").GetGuid());
        Assert.Equal(deletedAt, payload.GetProperty("deletedAt").GetDateTimeOffset());
        Assert.Equal(deletedAt, root.GetProperty("occurredAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task AC_3_create_201_vendor_token_market_header()
    {
        var vendorId = Guid.NewGuid();
        var clock = _fixture.Clock.GetUtcNow();

        using var request = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            VendorToken(vendorId),
            VendorHttp.ItemJson("Kamp Kamerası", "45.00", "EUR", "/items/de-camera.jpg"));
        using var response = await _fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var body = await VendorHttp.ReadJsonAsync(response);
        var itemId = body.GetProperty("id").GetGuid();

        Assert.NotEqual(Guid.Empty, itemId);
        Assert.Equal(vendorId, body.GetProperty("vendorId").GetGuid());
        Assert.Equal("DE", body.GetProperty("market").GetString());
        Assert.Equal("Kamp Kamerası", body.GetProperty("title").GetString());
        Assert.Equal(45.00m, body.GetProperty("price").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", body.GetProperty("price").GetProperty("currency").GetString());
        Assert.Equal("/items/de-camera.jpg", body.GetProperty("imageUrl").GetString());
        Assert.Equal($"{VendorHttp.ItemsPath}/{itemId}", response.Headers.Location?.OriginalString);

        await using var db = _fixture.Database.CreateDbContext();

        var stored = await db.Items.AsNoTracking().SingleAsync(item => item.Id == itemId);
        Assert.Equal(vendorId, stored.VendorId);
        Assert.Equal("DE", stored.Market);
        Assert.Equal(clock, stored.CreatedAt);
        Assert.Equal(clock, stored.UpdatedAt);
        Assert.Null(stored.DeletedAt);

        var messages = await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Type == "item.upserted")
            .ToListAsync();
        var message = messages.Single(candidate => PayloadItemId(candidate.Payload) == itemId);

        AssertUpsertedEnvelope(
            message,
            itemId,
            vendorId,
            "DE",
            "Kamp Kamerası",
            45.00m,
            "EUR",
            clock);
    }

    [Fact]
    public async Task AC_3_outbox_hatasinda_urun_ve_olay_yazilmaz()
    {
        var vendorId = Guid.NewGuid();

        int itemsBefore;
        int outboxBefore;

        await using (var db = _fixture.Database.CreateDbContext())
        {
            itemsBefore = await db.Items.CountAsync();
            outboxBefore = await db.OutboxMessages.CountAsync();
        }

        await using var factory = _fixture.CreateInterceptingFactory(
            new CatalogOutboxInsertFailingInterceptor());
        using var client = factory.CreateClient();

        using var request = VendorHttp.Request(
            HttpMethod.Post,
            VendorHttp.ItemsPath,
            "DE",
            VendorToken(vendorId),
            VendorHttp.ItemJson("Atomik Ürün", "10.00"));

        var failed = false;

        try
        {
            using var response = await client.SendAsync(request);
            failed = response.StatusCode == HttpStatusCode.InternalServerError;
        }
        catch (Exception)
        {
            // TestServer bazı sürümlerde unhandled istisnayı istemciye taşır; iki durum da kabul.
            failed = true;
        }

        Assert.True(failed, "outbox INSERT hatası istekte görünmeli.");

        await using var verify = _fixture.Database.CreateDbContext();
        Assert.Equal(itemsBefore, await verify.Items.CountAsync());
        Assert.Equal(outboxBefore, await verify.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task AC_6_update_200_alanlar_guncellenir_ve_updatedAt_ilerler()
    {
        var vendorId = Guid.NewGuid();
        var itemId = await CreateItemAsync(vendorId, "DE", title: "Eski Başlık", imageUrl: "/items/de-tent.jpg");

        var before = _fixture.Clock.GetUtcNow();
        _fixture.Clock.Advance(TimeSpan.FromHours(1));
        var after = _fixture.Clock.GetUtcNow();

        var (status, body) = await SendAsync(
            HttpMethod.Put,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            vendorId,
            VendorHttp.ItemJson("Yeni Başlık", "99.50", "EUR"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Yeni Başlık", body.GetProperty("title").GetString());
        Assert.Equal(99.50m, body.GetProperty("price").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", body.GetProperty("price").GetProperty("currency").GetString());
        Assert.Equal("DE", body.GetProperty("market").GetString());
        Assert.Equal(vendorId, body.GetProperty("vendorId").GetGuid());
        Assert.Equal(after, body.GetProperty("updatedAt").GetDateTimeOffset());

        // imageUrl gönderilmedi → tam değiştirme: temizlenir (AC-5).
        Assert.Equal(JsonValueKind.Null, body.GetProperty("imageUrl").ValueKind);

        await using var db = _fixture.Database.CreateDbContext();

        var stored = await db.Items.AsNoTracking().SingleAsync(item => item.Id == itemId);
        Assert.Equal("Yeni Başlık", stored.Title);
        Assert.Equal(99.50m, stored.Amount);
        Assert.Null(stored.ImageUrl);
        Assert.Equal(vendorId, stored.VendorId);
        Assert.Equal("DE", stored.Market);
        Assert.True(stored.UpdatedAt > before);
        Assert.Equal(after, stored.UpdatedAt);

        var upserts = await db.OutboxMessages.AsNoTracking()
            .Where(message => message.Type == "item.upserted")
            .ToListAsync();
        var updateEvent = upserts
            .Where(candidate => PayloadItemId(candidate.Payload) == itemId)
            .OrderByDescending(candidate => candidate.OccurredAt)
            .First();

        AssertUpsertedEnvelope(updateEvent, itemId, vendorId, "DE", "Yeni Başlık", 99.50m, "EUR", after);
    }

    [Fact]
    public async Task AC_7_delete_204_soft_delete_ve_item_deleted_olayi()
    {
        var vendorId = Guid.NewGuid();
        var itemId = await CreateItemAsync(vendorId, "DE", title: "Silinecek Ürün");

        var before = _fixture.Clock.GetUtcNow();
        _fixture.Clock.Advance(TimeSpan.FromMinutes(30));
        var deletedAt = _fixture.Clock.GetUtcNow();

        var (deleteStatus, _) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            vendorId);

        Assert.Equal(HttpStatusCode.NoContent, deleteStatus);

        await using (var db = _fixture.Database.CreateDbContext())
        {
            // D-P25-3: satır silinmez; deleted_at işaretlenir.
            var stored = await db.Items.AsNoTracking().SingleAsync(item => item.Id == itemId);
            Assert.Equal(deletedAt, stored.DeletedAt);
            Assert.True(stored.DeletedAt > before);
            // updated_at içerik değişikliği değildir; silme onu ilerletmez.
            Assert.Equal(before, stored.UpdatedAt);

            var messages = await db.OutboxMessages.AsNoTracking()
                .Where(message => message.Type == "item.deleted")
                .ToListAsync();
            var message = messages.Single(candidate => PayloadItemId(candidate.Payload) == itemId);

            AssertDeletedEnvelope(message, itemId, vendorId, "DE", deletedAt);
        }

        // AC-7: public liste/detayda görünmez.
        using (var listRequest = VendorHttp.Request(HttpMethod.Get, "/api/items?pageSize=100", "DE"))
        using (var listResponse = await _fixture.Client.SendAsync(listRequest))
        {
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);

            var list = await VendorHttp.ReadJsonAsync(listResponse);
            var ids = list.GetProperty("items")
                .EnumerateArray()
                .Select(item => item.GetProperty("id").GetGuid())
                .ToList();

            Assert.DoesNotContain(itemId, ids);
        }

        using (var detailRequest = VendorHttp.Request(HttpMethod.Get, $"/api/items/{itemId}", "DE"))
        using (var detailResponse = await _fixture.Client.SendAsync(detailRequest))
        {
            Assert.Equal(HttpStatusCode.NotFound, detailResponse.StatusCode);

            var detail = await VendorHttp.ReadJsonAsync(detailResponse);
            Assert.Equal("item.not_found", detail.GetProperty("code").GetString());
        }

        // AC-7: ikinci DELETE 404.
        var (secondStatus, secondBody) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            vendorId);

        Assert.Equal(HttpStatusCode.NotFound, secondStatus);
        Assert.Equal("item.not_found", secondBody.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_7_silinen_urun_satıcı_listesinde_gorunmez()
    {
        var vendorId = Guid.NewGuid();
        var itemId = await CreateItemAsync(vendorId, "DE", title: "Listeden Düşecek");

        var (beforeStatus, beforeBody) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?pageSize=100",
            "DE",
            vendorId);

        Assert.Equal(HttpStatusCode.OK, beforeStatus);
        Assert.Equal(1, beforeBody.GetProperty("totalCount").GetInt32());

        var (deleteStatus, _) = await SendAsync(
            HttpMethod.Delete,
            $"{VendorHttp.ItemsPath}/{itemId}",
            "DE",
            vendorId);
        Assert.Equal(HttpStatusCode.NoContent, deleteStatus);

        var (afterStatus, afterBody) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?pageSize=100",
            "DE",
            vendorId);

        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(0, afterBody.GetProperty("totalCount").GetInt32());
        Assert.Empty(afterBody.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task REQ_8_liste_yalniz_cagiranin_ve_pazarin_urunlerini_doner()
    {
        var vendorA = Guid.NewGuid();
        var vendorB = Guid.NewGuid();

        var deItem = await CreateItemAsync(vendorA, "DE", title: "A DE");
        var usItem = await CreateItemAsync(vendorA, "US", title: "A US", currency: "USD");
        var foreignItem = await CreateItemAsync(vendorB, "DE", title: "B DE");

        var (deStatus, deBody) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?pageSize=100",
            "DE",
            vendorA);

        Assert.Equal(HttpStatusCode.OK, deStatus);
        var deIds = deBody.GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())
            .ToArray();

        Assert.Equal(new[] { deItem }, deIds);
        Assert.Equal(1, deBody.GetProperty("totalCount").GetInt32());
        Assert.DoesNotContain(foreignItem, deIds);
        Assert.DoesNotContain(usItem, deIds);

        var (usStatus, usBody) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?pageSize=100",
            "US",
            vendorA);

        Assert.Equal(HttpStatusCode.OK, usStatus);
        var usItems = usBody.GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(usItems);
        Assert.Equal(usItem, usItems[0].GetProperty("id").GetGuid());
        Assert.Equal("USD", usItems[0].GetProperty("price").GetProperty("currency").GetString());

        // B kendi ürününü görür, A'nınkini değil.
        var (foreignStatus, foreignBody) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?pageSize=100",
            "DE",
            vendorB);

        Assert.Equal(HttpStatusCode.OK, foreignStatus);
        var foreignIds = foreignBody.GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("id").GetGuid())
            .ToArray();
        Assert.Equal(new[] { foreignItem }, foreignIds);
    }

    [Fact]
    public async Task REQ_8_demo_vendor_de_seed_urunlerini_gorur()
    {
        var (status, body) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?pageSize=100",
            "DE",
            DemoVendorId);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(9, body.GetProperty("totalCount").GetInt32());

        var titles = body.GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("title").GetString())
            .ToList();

        Assert.Contains("Kamera", titles);
        Assert.All(
            body.GetProperty("items").EnumerateArray(),
            item => Assert.Equal(DemoVendorId, item.GetProperty("vendorId").GetGuid()));
    }

    [Theory]
    [InlineData("pageSize=0", 400, "pageSize")]
    [InlineData("pageSize=101", 400, "pageSize")]
    [InlineData("page=0", 400, "page")]
    [InlineData("pageSize=1", 200, null)]
    [InlineData("pageSize=100", 200, null)]
    [InlineData("page=1", 200, null)]
    public async Task REQ_8_liste_sayfalama_sinirlari(string query, int expectedStatus, string? errorField)
    {
        var vendorId = Guid.NewGuid();
        await CreateItemAsync(vendorId, "DE", title: "Sayfa 1");
        await CreateItemAsync(vendorId, "DE", title: "Sayfa 2");
        await CreateItemAsync(vendorId, "DE", title: "Sayfa 3");

        var (status, body) = await SendAsync(
            HttpMethod.Get,
            $"{VendorHttp.ItemsPath}?{query}",
            "DE",
            vendorId);

        Assert.Equal(expectedStatus, (int)status);

        if (errorField is not null)
        {
            Assert.Equal("request.invalid", body.GetProperty("code").GetString());
            VendorHttp.AssertFieldError(body, errorField);
            return;
        }

        var items = body.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, body.GetProperty("totalCount").GetInt32());

        if (query == "pageSize=1")
        {
            Assert.Single(items);
            Assert.Equal(1, body.GetProperty("pageSize").GetInt32());
        }
        else if (query == "pageSize=100")
        {
            Assert.Equal(3, items.Length);
        }
        else
        {
            Assert.Equal(1, body.GetProperty("page").GetInt32());
            Assert.Equal(3, items.Length);
        }
    }

    [Fact]
    public async Task REQ_8_liste_varsayilan_sayfalama_yirmi()
    {
        var vendorId = Guid.NewGuid();
        await CreateItemAsync(vendorId, "DE");

        var (status, body) = await SendAsync(
            HttpMethod.Get,
            VendorHttp.ItemsPath,
            "DE",
            vendorId);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, body.GetProperty("page").GetInt32());
        Assert.Equal(20, body.GetProperty("pageSize").GetInt32());
    }
}
