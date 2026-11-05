using System.Text.Json;
using Booking.Api.Booking;
using Booking.Api.Outbox;
using Booking.Tests.Infrastructure;
using Kirala.Messaging.Outbox;
using OutboxMetrics = Booking.Api.Outbox.OutboxMetrics;
using OutboxMessage = Booking.Api.Booking.OutboxMessage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Booking.Tests;

/// <summary>AC-1/2/3/10: outbox yayıncısı gerçek Postgres + <see cref="FakeOutboxTransport"/> ile.</summary>
[Collection("booking-db")]
public class OutboxPublisherTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_1_yayinlanan_satir_isaretlenir_ve_tekrar_yayinlanmaz()
    {
        await ResetOutboxAsync();
        var clock = fixture.CreateClock();
        var first = NewOutbox("booking.confirmed", clock.GetUtcNow().AddSeconds(-20));
        var second = NewOutbox("booking.cancelled", clock.GetUtcNow().AddSeconds(-10));
        await SeedAsync(first, second);

        await using var host = CreateDispatcher(clock);

        var published = await host.Dispatcher.RunOnceAsync(CancellationToken.None);

        Assert.Equal(2, published);
        Assert.Equal(2, host.Transport.Published.Count);

        // Gövde DB'deki jsonb metni aynen gider (yeniden serileştirme yok).
        await using var db = fixture.CreateDbContext();
        var stored = await db.OutboxMessages
            .AsNoTracking()
            .OrderBy(message => message.OccurredAt)
            .ToListAsync();

        Assert.Equal(
            stored.Select(message => message.Payload),
            host.Transport.Published.Select(message => message.Payload));
        Assert.Equal(
            stored.Select(message => message.Type),
            host.Transport.Published.Select(message => message.Type));

        await AssertPublishedAsync(first.Id, second.Id);

        // AC-1: işaretlenen satır sonraki turda yayınlanmaz.
        Assert.Equal(0, await host.Dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(2, host.Transport.Published.Count);
    }

    [Fact]
    public async Task AC_2_hata_yayini_erteler_ve_event_id_korunur()
    {
        await ResetOutboxAsync();
        var clock = fixture.CreateClock();
        var message = NewOutbox("booking.confirmed", clock.GetUtcNow().AddSeconds(-5));
        await SeedAsync(message);

        await using var host = CreateDispatcher(clock);
        host.Transport.FailuresRemaining = 1;

        // AC-2: onay yok → published_at null kalır, yayın sayısı 0.
        Assert.Equal(0, await host.Dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Empty(host.Transport.Published);
        await AssertUnpublishedAsync(message.Id);

        // AC-2: sonraki tur aynı satırı, aynı eventId ile yeniden dener.
        Assert.Equal(1, await host.Dispatcher.RunOnceAsync(CancellationToken.None));

        var delivered = Assert.Single(host.Transport.Published);

        // jsonb metni DB'den okunduğu haliyle (aynen) gönderilir.
        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.OutboxMessages
                .AsNoTracking()
                .SingleAsync(candidate => candidate.Id == message.Id);
            Assert.Equal(stored.Payload, delivered.Payload);
        }

        using var document = JsonDocument.Parse(delivered.Payload);
        Assert.Equal(message.Id, document.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal("booking.confirmed", document.RootElement.GetProperty("type").GetString());

        await AssertPublishedAsync(message.Id);
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(20, 20, 0)]
    [InlineData(21, 20, 1)]
    [InlineData(25, 20, 5)]
    public async Task AC_3_batch_siniri_uygulanir(int rowCount, int firstRound, int secondRound)
    {
        await ResetOutboxAsync();
        var clock = fixture.CreateClock();
        var rows = Enumerable
            .Range(0, rowCount)
            .Select(index => NewOutbox("booking.confirmed", clock.GetUtcNow().AddSeconds(-rowCount + index)))
            .ToArray();
        await SeedAsync(rows);

        await using var host = CreateDispatcher(clock);

        Assert.Equal(firstRound, await host.Dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(firstRound, host.Transport.Published.Count);

        Assert.Equal(secondRound, await host.Dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(rowCount, host.Transport.Published.Count);
    }

    [Fact]
    public async Task AC_10_bos_outbox_turu_yan_etkisiz()
    {
        await ResetOutboxAsync();
        var clock = fixture.CreateClock();

        await using var host = CreateDispatcher(clock);

        Assert.Equal(0, await host.Dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Empty(host.Transport.Published);

        await using var db = fixture.CreateDbContext();
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
    }

    private DispatcherHost CreateDispatcher(FakeTimeProvider clock)
        => new(
            fixture.BuildOutboxServiceProvider(clock),
            clock,
            new OutboxOptions { BatchSize = 20 });

    private static OutboxMessage NewOutbox(string type, DateTimeOffset occurredAt)
    {
        var eventId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new
        {
            eventId,
            type,
            schemaVersion = 1,
            occurredAt,
            producer = "booking",
            traceId = "trace-" + eventId.ToString("N")[..8],
            payload = new { bookingId = Guid.NewGuid() },
        });

        return new OutboxMessage
        {
            Id = eventId,
            Type = type,
            Payload = payload,
            OccurredAt = occurredAt,
            Attempts = 0,
        };
    }

    private async Task SeedAsync(params OutboxMessage[] messages)
    {
        await using var db = fixture.CreateDbContext();
        db.OutboxMessages.AddRange(messages);
        await db.SaveChangesAsync();
    }

    private async Task ResetOutboxAsync()
    {
        await using var db = fixture.CreateDbContext();
        await db.OutboxMessages.ExecuteDeleteAsync();
    }

    private async Task AssertPublishedAsync(params Guid[] ids)
    {
        await using var db = fixture.CreateDbContext();
        var rows = await db.OutboxMessages
            .AsNoTracking()
            .Where(message => ids.Contains(message.Id))
            .ToListAsync();

        Assert.Equal(ids.Length, rows.Count);
        Assert.All(rows, row => Assert.NotNull(row.PublishedAt));
    }

    private async Task AssertUnpublishedAsync(Guid id)
    {
        await using var db = fixture.CreateDbContext();
        var row = await db.OutboxMessages.AsNoTracking().SingleAsync(message => message.Id == id);

        Assert.Null(row.PublishedAt);
    }

    private sealed class DispatcherHost : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public DispatcherHost(ServiceProvider provider, TimeProvider clock, OutboxOptions options)
        {
            _provider = provider;
            Dispatcher = new OutboxDispatcher(
                provider.GetRequiredService<IServiceScopeFactory>(),
                Transport,
                Options.Create(options),
                provider.GetRequiredService<OutboxMetrics>(),
                clock,
                NullLogger<OutboxDispatcher>.Instance);
        }

        public FakeOutboxTransport Transport { get; } = new();

        public OutboxDispatcher Dispatcher { get; }

        public ValueTask DisposeAsync() => _provider.DisposeAsync();
    }
}
