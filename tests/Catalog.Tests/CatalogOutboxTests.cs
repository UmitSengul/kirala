using System.Diagnostics.Metrics;
using System.Text.Json;
using Catalog.Api.Data;
using Catalog.Api.Outbox;
using Catalog.Tests.Infrastructure;
using Kirala.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Catalog.Tests;

/// <summary>
/// P4-A / spec 0008 AC-1…AC-3: seed ürün + outbox aynı transaction, yayın onayı sonrası
/// published_at, ve item-upserted.v1 zarfının alan kümesi.
/// </summary>
public class CatalogOutboxTests : IClassFixture<CatalogFixture>
{
    private static readonly Guid DeCameraId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly DateTimeOffset TestNow = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly CatalogFixture _fixture;

    public CatalogOutboxTests(CatalogFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task AC_1_seed_ile_ayni_transactionda()
    {
        await ResetAsync();

        // Outbox INSERT'i patlarsa ürünler de geri alınmalı: aynı SaveChanges/transaction.
        var failingOptions = new DbContextOptionsBuilder<CatalogDbContext>()
            .UseNpgsql(_fixture.Database.ConnectionString)
            .AddInterceptors(new CatalogOutboxInsertFailingInterceptor())
            .Options;

        await using (var failingDb = new CatalogDbContext(failingOptions))
        {
            var exception = await Assert.ThrowsAnyAsync<Exception>(
                () => CatalogSeed.SeedAsync(
                    failingDb,
                    new FakeCatalogTimeProvider(TestNow),
                    CancellationToken.None));
            Assert.Contains("outbox", exception.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        await using (var db = _fixture.Database.CreateDbContext())
        {
            Assert.Equal(0, await db.Items.CountAsync());
            Assert.Equal(0, await db.OutboxMessages.CountAsync());
        }

        // Başarılı seed: her ürün için bir item.upserted satırı, tek SaveChanges içinde.
        Assert.Equal(CatalogSeed.Items.Length, await SeedAsync());

        await using (var db = _fixture.Database.CreateDbContext())
        {
            var items = await db.Items.AsNoTracking().ToListAsync();
            Assert.Equal(CatalogSeed.Items.Length, items.Count);
            Assert.All(items, item => Assert.Equal(item.CreatedAt, item.UpdatedAt));

            var events = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Equal(CatalogSeed.Items.Length, events.Count);
            Assert.All(events, message => Assert.Equal("item.upserted", message.Type));
            Assert.All(events, message => Assert.Null(message.PublishedAt));
            Assert.All(events, message => Assert.Equal(0, message.Attempts));
            // occurredAt olayın üretim anıdır; ürünün updatedAt'i (SeededAt) payload'da kalır.
            Assert.All(events, message => Assert.Equal(TestNow, message.OccurredAt));

            var expectedEventIds = CatalogSeed.Items
                .Select(item => CatalogSeed.SeedEventId(item.Id))
                .OrderBy(id => id)
                .ToArray();
            var actualEventIds = events.Select(message => message.Id).OrderBy(id => id).ToArray();
            Assert.Equal(expectedEventIds, actualEventIds);

            var expectedItemIds = CatalogSeed.Items.Select(item => item.Id).OrderBy(id => id).ToArray();
            var actualItemIds = events
                .Select(message => ReadItemId(message.Payload))
                .OrderBy(id => id)
                .ToArray();
            Assert.Equal(expectedItemIds, actualItemIds);
        }

        // Idempotent seed: ikinci kez çalışınca yeni olay/ürün yazılmaz; occurredAt değişmez.
        Assert.Equal(0, await SeedAsync(TestNow.AddHours(1)));

        await using (var db = _fixture.Database.CreateDbContext())
        {
            Assert.Equal(CatalogSeed.Items.Length, await db.OutboxMessages.CountAsync());
            Assert.Equal(CatalogSeed.Items.Length, await db.Items.CountAsync());
            Assert.All(
                await db.OutboxMessages.AsNoTracking().ToListAsync(),
                message => Assert.Equal(TestNow, message.OccurredAt));
        }
    }

    [Fact]
    public async Task AC_2_yayin_ack_sonrasi()
    {
        await ResetAndSeedAsync();

        var clock = new FakeCatalogTimeProvider(TestNow);
        var transport = new FakeCatalogOutboxTransport();
        await using var provider = BuildOutboxProvider(clock);
        var dispatcher = CreateDispatcher(provider, clock, transport);

        // AC-2: onay (ack) gelmeden published_at yazılmaz.
        transport.BeforeAck = async message =>
        {
            await using var db = _fixture.Database.CreateDbContext();
            var eventId = ReadEventId(message.Payload);
            var row = await db.OutboxMessages
                .AsNoTracking()
                .SingleAsync(candidate => candidate.Id == eventId);
            Assert.Null(row.PublishedAt);
        };

        transport.FailuresRemaining = 1;

        // İlk tur nack alır: satır yayınlanmamış kalır, tur durur (head-of-line).
        Assert.Equal(0, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Empty(transport.Published);
        Assert.Single(transport.Attempts);

        await using (var db = _fixture.Database.CreateDbContext())
        {
            var attemptedId = ReadEventId(transport.Attempts[0].Payload);
            var row = await db.OutboxMessages.AsNoTracking().SingleAsync(candidate => candidate.Id == attemptedId);
            Assert.Null(row.PublishedAt);
            Assert.Equal(1, row.Attempts);
        }

        // AC-2: sonraki tur aynı eventId ile yeniden dener; ack sonrası published_at dolar.
        Assert.Equal(CatalogSeed.Items.Length, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(CatalogSeed.Items.Length, transport.Published.Count);
        Assert.Equal(transport.Attempts[0].Payload, transport.Attempts[1].Payload);

        await using (var db = _fixture.Database.CreateDbContext())
        {
            var rows = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Equal(CatalogSeed.Items.Length, rows.Count);
            Assert.All(rows, row => Assert.NotNull(row.PublishedAt));
            Assert.All(rows, row => Assert.Equal(TestNow, row.PublishedAt));
        }

        // Onaylanan satırlar sonraki turda yeniden yayınlanmaz.
        Assert.Equal(0, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(CatalogSeed.Items.Length, transport.Published.Count);
    }

    [Fact]
    public async Task AC_3_zarf_semaya_uyar()
    {
        await ResetAndSeedAsync();

        await using var db = _fixture.Database.CreateDbContext();
        var eventId = CatalogSeed.SeedEventId(DeCameraId);
        var message = await db.OutboxMessages
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == eventId);

        using var document = JsonDocument.Parse(message.Payload);
        var root = document.RootElement;

        Assert.Equal(
            new[] { "eventId", "occurredAt", "payload", "producer", "schemaVersion", "traceId", "type" },
            FieldNames(root));

        Assert.Equal(eventId, root.GetProperty("eventId").GetGuid());
        Assert.Equal("item.upserted", root.GetProperty("type").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(TestNow, root.GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal(TestNow, message.OccurredAt);
        Assert.Equal("catalog", root.GetProperty("producer").GetString());
        Assert.Equal("seed", root.GetProperty("traceId").GetString());

        var payload = root.GetProperty("payload");
        Assert.Equal(
            new[] { "imageUrl", "itemId", "marketId", "price", "title", "updatedAt", "vendorId" },
            FieldNames(payload));

        Assert.Equal(DeCameraId, payload.GetProperty("itemId").GetGuid());
        Assert.Equal("DE", payload.GetProperty("marketId").GetString());
        Assert.Equal("Kamera", payload.GetProperty("title").GetString());
        Assert.Equal(
            Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
            payload.GetProperty("vendorId").GetGuid());
        Assert.Equal("/items/de-camera.jpg", payload.GetProperty("imageUrl").GetString());
        Assert.Equal(CatalogSeed.SeededAt, payload.GetProperty("updatedAt").GetDateTimeOffset());

        var price = payload.GetProperty("price");
        Assert.Equal(new[] { "amount", "currency" }, FieldNames(price));
        Assert.Equal(45.00m, price.GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", price.GetProperty("currency").GetString());

        // Şema additionalProperties=false: her seed olayı aynı alan kümesini taşımalı.
        var events = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Equal(CatalogSeed.Items.Length, events.Count);

        foreach (var candidate in events)
        {
            using var candidateDocument = JsonDocument.Parse(candidate.Payload);
            var candidateRoot = candidateDocument.RootElement;

            Assert.Equal(FieldNames(root), FieldNames(candidateRoot));
            Assert.Equal("catalog", candidateRoot.GetProperty("producer").GetString());
            Assert.Equal("item.upserted", candidateRoot.GetProperty("type").GetString());
            Assert.Equal(1, candidateRoot.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(FieldNames(payload), FieldNames(candidateRoot.GetProperty("payload")));
        }
    }

    private async Task ResetAsync()
    {
        await using var db = _fixture.Database.CreateDbContext();
        await db.OutboxMessages.ExecuteDeleteAsync();
        await db.Items.ExecuteDeleteAsync();
    }

    private async Task ResetAndSeedAsync()
    {
        await ResetAsync();
        Assert.Equal(CatalogSeed.Items.Length, await SeedAsync());
    }

    private async Task<int> SeedAsync(DateTimeOffset? at = null)
    {
        await using var db = _fixture.Database.CreateDbContext();
        var clock = new FakeCatalogTimeProvider(at ?? TestNow);
        return await CatalogSeed.SeedAsync(db, clock, CancellationToken.None);
    }

    private ServiceProvider BuildOutboxProvider(FakeCatalogTimeProvider clock)
    {
        var services = new ServiceCollection();

        services.AddMetrics();
        services.AddDbContext<CatalogDbContext>(options => options.UseNpgsql(_fixture.Database.ConnectionString));
        services.AddSingleton<TimeProvider>(clock);
        services.AddScoped<IOutboxSource, CatalogOutboxSource>();
        services.AddSingleton(provider => new Kirala.Messaging.Outbox.OutboxMetrics(
            provider.GetRequiredService<IMeterFactory>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            "Kirala.Catalog.Test"));

        return services.BuildServiceProvider();
    }

    private static OutboxDispatcher CreateDispatcher(
        ServiceProvider provider,
        FakeCatalogTimeProvider clock,
        FakeCatalogOutboxTransport transport) =>
        new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            transport,
            Options.Create(new OutboxOptions { BatchSize = 100 }),
            provider.GetRequiredService<Kirala.Messaging.Outbox.OutboxMetrics>(),
            clock,
            NullLogger<OutboxDispatcher>.Instance);

    private static Guid ReadEventId(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.GetProperty("eventId").GetGuid();
    }

    private static Guid ReadItemId(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.GetProperty("payload").GetProperty("itemId").GetGuid();
    }

    private static string[] FieldNames(JsonElement element) =>
        element
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
}
