using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Search.Api.Admin;
using Search.Api.Data;
using Search.Api.Metrics;
using Search.Tests.Infrastructure;

namespace Search.Tests;

/// <summary>
/// P4-B / spec 0008 AC-5…AC-9: gerçek RabbitMQ + gerçek MongoDB üzerinden tüketici, inbox,
/// updatedAt guard'ı, DLQ ve replay.
/// </summary>
public class SearchConsumerTests
{
    private static readonly DateTimeOffset FirstUpdatedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SecondUpdatedAt = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset BarrierUpdatedAt = new(2026, 6, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AC_5_olay_indekse_yazilir()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();
        var eventId = Guid.NewGuid();

        await env.Rabbit!.PublishToMainAsync(TestEventFactory.ItemUpserted(
            eventId,
            itemId,
            "DE",
            "Kamera",
            45.00m,
            "EUR",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        var item = await ReadItemAsync(db, itemId);

        Assert.NotNull(item);
        Assert.Equal("DE", item.MarketId);
        Assert.Equal("Kamera", item.Title);
        Assert.Equal(45.00m, (decimal)item.Price.Amount);
        Assert.Equal("EUR", item.Price.Currency);
        Assert.Equal(FirstUpdatedAt, item.UpdatedAt);
        Assert.NotEqual(default, item.IndexedAt);
        Assert.Equal(1L, await CountItemsAsync(db));
        Assert.Equal(1L, await CountInboxAsync(db));

        // Para Mongo'da Decimal128; double/float değil.
        var raw = await env.Mongo.Database
            .GetCollection<BsonDocument>("items")
            .Find(Builders<BsonDocument>.Filter.Eq("_id", itemId))
            .SingleOrDefaultAsync();

        Assert.NotNull(raw);
        Assert.Equal(itemId, raw["_id"].AsGuid);
        Assert.Equal(BsonType.Decimal128, raw["price"]["amount"].BsonType);
        Assert.Equal(45.00m, (decimal)raw["price"]["amount"].AsDecimal128);

        // INC-41: tarihler alt belge değil BSON date olmalı (sıralama/aralık sorgusu için).
        Assert.Equal(BsonType.DateTime, raw["updatedAt"].BsonType);
        Assert.Equal(BsonType.DateTime, raw["indexedAt"].BsonType);
        Assert.Equal(FirstUpdatedAt.UtcDateTime, raw["updatedAt"].ToUniversalTime());
    }

    [Fact]
    public async Task AC_6_ayni_olay_tek_kez()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();
        var body = TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "US",
            "Camera",
            50.00m,
            "USD",
            FirstUpdatedAt);

        await env.Rabbit!.PublishToMainAsync(body);
        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        var afterFirst = await ReadItemAsync(db, itemId);
        Assert.NotNull(afterFirst);

        // Aynı eventId ikinci kez: işleme yok, ack, duplicate metriği.
        await env.Rabbit.PublishToMainAsync(body);
        await env.Metrics.WaitForAsync(
            SearchMetrics.InboxDuplicatesTotalName,
            1,
            TimeSpan.FromSeconds(20));

        var afterSecond = await ReadItemAsync(db, itemId);

        Assert.NotNull(afterSecond);
        Assert.Equal(afterFirst.IndexedAt, afterSecond.IndexedAt);
        Assert.Equal(1L, await CountItemsAsync(db));
        Assert.Equal(1L, await CountInboxAsync(db));
        Assert.Equal(1L, env.Metrics.Value(SearchMetrics.IndexedTotalName));
        Assert.Equal(1L, env.Metrics.Value(SearchMetrics.InboxDuplicatesTotalName));
    }

    [Fact]
    public async Task AC_7_eski_olay_yok_sayilir()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();

        await env.Rabbit!.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "DE",
            "Kamera",
            45.00m,
            "EUR",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "DE",
            "Kamera Pro",
            55.00m,
            "EUR",
            SecondUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 2, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        var afterNewer = await ReadItemAsync(db, itemId);
        Assert.NotNull(afterNewer);

        // Eski updatedAt taşıyan yeni bir olay: indeks geriye çekilmemeli.
        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "DE",
            "Kamera Eski",
            10.00m,
            "EUR",
            FirstUpdatedAt));

        // Bariyer: başka item'lı geçerli olay; işlendiğinde eski olay da işlenmiş olur (tek tüketici, sıralı).
        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "US",
            "Barrier",
            1.00m,
            "USD",
            BarrierUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 3, TimeSpan.FromSeconds(20));

        var afterStale = await ReadItemAsync(db, itemId);

        Assert.NotNull(afterStale);
        Assert.Equal("Kamera Pro", afterStale.Title);
        Assert.Equal(55.00m, (decimal)afterStale.Price.Amount);
        Assert.Equal(SecondUpdatedAt, afterStale.UpdatedAt);
        Assert.Equal(afterNewer.IndexedAt, afterStale.IndexedAt);

        // İki geçerli + eski + bariyer = 4 inbox kaydı; eski olay da işlendi (ama indekse dokunmadı).
        Assert.Equal(4L, await CountInboxAsync(db));
    }

    [Fact]
    public async Task AC_8_zehirli_mesaj_dlq()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        await env.Rabbit!.PublishToMainAsync(TestEventFactory.Poison());

        await env.Metrics.WaitForAsync(SearchMetrics.DlqTotalName, 1, TimeSpan.FromSeconds(30));

        var deadLetter = await env.Rabbit.GetFromDeadLetterAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(3, RabbitTestBroker.ReadHeaderInt(deadLetter.BasicProperties.Headers, "attempts"));
        Assert.Equal(
            env.QueueName,
            RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-original-queue"));

        var reason = RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-reason");
        Assert.False(string.IsNullOrWhiteSpace(reason));

        Assert.Equal(1L, env.Metrics.Value(SearchMetrics.DlqTotalName));

        // Ana kuyruk akmaya devam eder: sonraki geçerli mesaj işlenir.
        var itemId = Guid.NewGuid();
        await env.Rabbit.PublishToMainAsync(TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "TR",
            "Kamera",
            1500.00m,
            "TRY",
            FirstUpdatedAt));

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        Assert.NotNull(await ReadItemAsync(db, itemId));

        // Servis ayakta.
        var health = await env.Client.GetAsync("/health");
        health.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task AC_9_dlq_replay()
    {
        await using var env = await SearchTestEnvironment.StartAsync();

        var itemId = Guid.NewGuid();
        var body = TestEventFactory.ItemUpserted(
            Guid.NewGuid(),
            itemId,
            "RU",
            "Камера",
            4500.00m,
            "RUB",
            FirstUpdatedAt);

        // DLQ'ya düşmüş gibi yayınla; replay attempts'i sıfırlayıp ana kuyruğa taşımalı.
        await env.Rabbit!.PublishToDeadLetterAsync(body, new Dictionary<string, object?>
        {
            ["attempts"] = 3,
            ["x-original-queue"] = env.QueueName,
            ["x-reason"] = "test poison",
        });

        var response = await env.Client.PostAsync(AdminEndpoints.ReplayDlqPath, content: null);
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, payload.GetProperty("replayed").GetInt32());

        await env.Metrics.WaitForAsync(SearchMetrics.IndexedTotalName, 1, TimeSpan.FromSeconds(20));

        var db = env.Factory.Services.GetRequiredService<MongoDbContext>();
        var item = await ReadItemAsync(db, itemId);

        Assert.NotNull(item);
        Assert.Equal("RU", item.MarketId);
        Assert.Equal(4500.00m, (decimal)item.Price.Amount);
        Assert.Equal(1L, await CountInboxAsync(db));
    }

    [Fact]
    public async Task AC_9_replay_production_yok()
    {
        await using var env = await SearchTestEnvironment.StartAsync(
            consumerEnabled: false,
            environmentName: "Production");

        var response = await env.Client.PostAsync(AdminEndpoints.ReplayDlqPath, content: null);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(AdminEndpoints.NotAllowedCode, payload.GetProperty("code").GetString());
    }

    private static async Task<SearchItemDocument?> ReadItemAsync(MongoDbContext db, Guid itemId) =>
        await db.Items.Find(item => item.Id == itemId).SingleOrDefaultAsync();

    private static Task<long> CountItemsAsync(MongoDbContext db) =>
        db.Items.CountDocumentsAsync(
            FilterDefinition<SearchItemDocument>.Empty,
            cancellationToken: CancellationToken.None);

    private static Task<long> CountInboxAsync(MongoDbContext db) =>
        db.Inbox.CountDocumentsAsync(
            FilterDefinition<InboxDocument>.Empty,
            cancellationToken: CancellationToken.None);
}
