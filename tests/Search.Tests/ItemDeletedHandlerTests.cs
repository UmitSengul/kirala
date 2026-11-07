using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Search.Api.Data;
using Search.Api.Metrics;
using Search.Tests.Infrastructure;

namespace Search.Tests;

/// <summary>
/// P20-A / AC-8: Search <c>item.deleted</c> tüketicisi. Gerçek RabbitMQ + MongoDB üzerinden
/// <c>item.*</c> binding'i, guard'lı silme, inbox idempotency'si ve bilinmeyen tipin DLQ yolu.
/// </summary>
public class ItemDeletedHandlerTests
{
    private static readonly DateTimeOffset FirstUpdatedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SecondUpdatedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DeletedAt = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AC_8_item_star_binding_upsert_ve_delete_ayni_kuyrukta()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();

        // Binding `item.*` olmalı: item.upserted de item.deleted de aynı kuyruğa düşer.
        await env.Rabbit!.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "DE",
            "Kamera",
            45.00m,
            "EUR",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        Assert.NotNull(await ReadItemAsync(db, itemId));

        await env.Rabbit!.PublishDeletedAsync(TestEventFactory.ItemDeleted(
            Guid.NewGuid(),
            itemId,
            "DE",
            DeletedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.DeletedTotalName, 1, TimeSpan.FromSeconds(20));

        Assert.Null(await ReadItemAsync(db, itemId));
        Assert.Equal(2L, await CountInboxAsync(db));
    }

    [Fact]
    public async Task AC_8_ayni_eventId_iki_kez_tek_silme()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();

        await env.Rabbit!.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "US",
            "Camera",
            50.00m,
            "USD",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var deleteBody = TestEventFactory.ItemDeleted(Guid.NewGuid(), itemId, "US", DeletedAt);

        await env.Rabbit.PublishDeletedAsync(deleteBody);
        await env.Metrics.WaitForAsync(SearchMetrics.DeletedTotalName, 1, TimeSpan.FromSeconds(20));

        // Aynı eventId ikinci kez: silme yok, ack, duplicate metriği.
        await env.Rabbit.PublishDeletedAsync(deleteBody);
        await env.Metrics.WaitForAsync(
            SearchMetrics.InboxDuplicatesTotalName,
            1,
            TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();

        Assert.Null(await ReadItemAsync(db, itemId));
        Assert.Equal(1L, env.Metrics.Value(SearchMetrics.DeletedTotalName));
        Assert.Equal(2L, await CountInboxAsync(db));
    }

    [Fact]
    public async Task AC_8_daha_yeni_guncelleme_varsa_silme_yok_sayilir()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();

        await env.Rabbit!.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "DE",
            "Kamera Pro",
            55.00m,
            "EUR",
            SecondUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        // deletedAt, dokümanın updatedAt'inden eski: guard silmeyi reddeder.
        await env.Rabbit.PublishDeletedAsync(TestEventFactory.ItemDeleted(
            Guid.NewGuid(),
            itemId,
            "DE",
            FirstUpdatedAt));

        // Bariyer: delete işlendikten sonra gelen geçerli olay (tek tüketici, sıralı).
        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "US",
            "Barrier",
            1.00m,
            "USD",
            DeletedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 2, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        var item = await ReadItemAsync(db, itemId);

        Assert.NotNull(item);
        Assert.Equal("Kamera Pro", item.Title);
        Assert.Equal(0L, env.Metrics.Value(SearchMetrics.DeletedTotalName));
        // upsert + reddedilen delete + bariyer = 3 inbox kaydı; reddedilen delete de deftere yazılır.
        Assert.Equal(3L, await CountInboxAsync(db));
    }

    [Fact]
    public async Task AC_8_dokuman_yoksa_silme_noop_hata_vermez()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        // Hiç upserted olmamış ürün için item.deleted: no-op, hata yok, inbox yazılır.
        await env.Rabbit!.PublishDeletedAsync(TestEventFactory.ItemDeleted(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "TR",
            DeletedAt));

        // Bariyer: delete işlendikten sonra gelen geçerli upsert.
        var barrierItemId = Guid.NewGuid();

        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            barrierItemId,
            "TR",
            "Kamera",
            1500.00m,
            "TRY",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();

        Assert.NotNull(await ReadItemAsync(db, barrierItemId));
        Assert.Equal(0L, env.Metrics.Value(SearchMetrics.DeletedTotalName));
        Assert.Equal(0L, env.Metrics.Value(SearchMetrics.DlqTotalName));
        Assert.Equal(2L, await CountInboxAsync(db));
    }

    [Fact]
    public async Task AC_8_bilinmeyen_tip_dlq_ve_akis_devam_eder()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        await env.Rabbit!.PublishToMainAsync(TestEventFactory.UnknownType(Guid.NewGuid()));

        await env.Metrics.WaitForAsync(SearchMetrics.DlqTotalName, 1, TimeSpan.FromSeconds(30));

        var deadLetter = await env.Rabbit.GetFromDeadLetterAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(3, RabbitTestBroker.ReadHeaderInt(deadLetter.BasicProperties.Headers, "attempts"));

        var reason = RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-reason");
        Assert.Contains("search.event.unknown_type", reason ?? string.Empty, StringComparison.Ordinal);

        // Ana kuyruk akmaya devam eder: sonraki geçerli olay işlenir.
        var itemId = Guid.NewGuid();
        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "RU",
            "Камера",
            4500.00m,
            "RUB",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        Assert.NotNull(await ReadItemAsync(db, itemId));
    }

    [Fact]
    public async Task AC_8_bozuk_json_dlq()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        await env.Rabbit!.PublishDeletedAsync(TestEventFactory.Poison());

        await env.Metrics.WaitForAsync(SearchMetrics.DlqTotalName, 1, TimeSpan.FromSeconds(30));

        var deadLetter = await env.Rabbit.GetFromDeadLetterAsync(TimeSpan.FromSeconds(5));
        var reason = RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-reason");

        Assert.Contains("search.event.invalid_payload", reason ?? string.Empty, StringComparison.Ordinal);
    }

    private static async Task<SearchItemDocument?> ReadItemAsync(MongoDbContext db, Guid itemId) =>
        await db.Items.Find(item => item.Id == itemId).SingleOrDefaultAsync();

    private static Task<long> CountInboxAsync(MongoDbContext db) =>
        db.Inbox.CountDocumentsAsync(
            FilterDefinition<InboxDocument>.Empty,
            cancellationToken: CancellationToken.None);
}
