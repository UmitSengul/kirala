using System.Diagnostics.Metrics;
using System.Text.Json;
using Kirala.Messaging.Outbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kirala.Messaging.Tests;

/// <summary>
/// AC-4: paylaşılan dispatcher. Sıra kaynaktan gelir; ilk yayın hatası turu durdurur
/// (head-of-line) ve batch sınırı uygulanır.
/// </summary>
public class OutboxDispatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AC_4_yayin_sirasi_ve_ilk_hata_turu_durdurur()
    {
        var clock = new FakeTimeProvider(Now);
        var source = new FakeOutboxSource();
        var first = NewMessage("event.a", Now.AddSeconds(-3));
        var second = NewMessage("event.b", Now.AddSeconds(-2));
        var third = NewMessage("event.c", Now.AddSeconds(-1));

        // Kaynak sırasız döner; dispatcher kaynağın sırasını korur (occurred_at, id).
        source.Rows.AddRange([third, first, second]);

        var transport = new FakeOutboxTransport { FailuresRemaining = 1, FailOnType = "event.b" };

        await using var provider = BuildProvider(clock, source);
        var dispatcher = CreateDispatcher(provider, clock, transport, new OutboxOptions { BatchSize = 10 });

        // İlk tur: A yayınlanır, B nack alır, C'ye hiç dokunulmaz.
        Assert.Equal(1, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(new[] { "event.a", "event.b" }, transport.Attempts);
        Assert.Equal(new[] { first.Id }, source.PublishedIds);
        Assert.Equal(new[] { second.Id }, source.FailedIds);
        Assert.Equal(Now, source.PublishedAt);

        // İkinci tur: B ve C; aynı eventId'ler yeniden dener.
        Assert.Equal(2, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(new[] { "event.a", "event.b", "event.b", "event.c" }, transport.Attempts);
        Assert.Equal(new[] { first.Id, second.Id, third.Id }, source.PublishedIds);
    }

    [Fact]
    public async Task AC_4_batch_siniri_uygulanir()
    {
        var clock = new FakeTimeProvider(Now);
        var source = new FakeOutboxSource();
        source.Rows.AddRange(
        [
            NewMessage("event.a", Now.AddSeconds(-3)),
            NewMessage("event.b", Now.AddSeconds(-2)),
            NewMessage("event.c", Now.AddSeconds(-1)),
        ]);

        var transport = new FakeOutboxTransport();

        await using var provider = BuildProvider(clock, source);
        var dispatcher = CreateDispatcher(provider, clock, transport, new OutboxOptions { BatchSize = 2 });

        Assert.Equal(2, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(2, transport.Published.Count);

        Assert.Equal(1, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(3, transport.Published.Count);

        Assert.Equal(0, await dispatcher.RunOnceAsync(CancellationToken.None));
        Assert.Equal(3, transport.Published.Count);
    }

    private static OutboxMessage NewMessage(string type, DateTimeOffset occurredAt) =>
        new(
            Guid.NewGuid(),
            type,
            JsonSerializer.Serialize(new { eventId = Guid.NewGuid(), type }),
            occurredAt,
            0);

    private static ServiceProvider BuildProvider(FakeTimeProvider clock, FakeOutboxSource source)
    {
        var services = new ServiceCollection();

        services.AddMetrics();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IOutboxSource>(source);
        services.AddSingleton(provider => new Kirala.Messaging.Outbox.OutboxMetrics(
            provider.GetRequiredService<IMeterFactory>(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            "Kirala.Messaging.Tests"));

        return services.BuildServiceProvider();
    }

    private static OutboxDispatcher CreateDispatcher(
        ServiceProvider provider,
        FakeTimeProvider clock,
        FakeOutboxTransport transport,
        OutboxOptions options) =>
        new(
            provider.GetRequiredService<IServiceScopeFactory>(),
            transport,
            Options.Create(options),
            provider.GetRequiredService<Kirala.Messaging.Outbox.OutboxMetrics>(),
            clock,
            NullLogger<OutboxDispatcher>.Instance);
}
