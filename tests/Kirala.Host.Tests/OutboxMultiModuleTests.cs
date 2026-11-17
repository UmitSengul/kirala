using System.Collections.Concurrent;
using Kirala.Host.Modules;
using Kirala.Messaging.Outbox;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kirala.Host.Tests;

/// <summary>
/// K3 regresyonu: tek host'ta Catalog **ve** Booking outbox'ları bağımsız yayınlanmalı.
/// <para>
/// Eski tuzak: iki modül de <c>AddScoped&lt;IOutboxSource&gt;</c> kaydedince "son kayıt kazanır" ve
/// bir modülün outbox'ı hiç yayınlanmazdı. K3'te kaynak/taşıma keyed'dir; bu test iki dispatcher'ın
/// da kendi kaynağını okuyup kendi taşımasına yayınladığını kanıtlar (DB/altyapı gerekmez: kaynak ve
/// taşımalar test çiftleriyle değiştirilir).
/// </para>
/// </summary>
public sealed class OutboxMultiModuleTests
{
    private const string CatalogKey = "catalog";
    private const string BookingKey = "booking";
    private const string PaymentKey = "payment";

    private static readonly Guid CatalogEventId = Guid.NewGuid();
    private static readonly Guid BookingEventId = Guid.NewGuid();
    private static readonly Guid PaymentEventId = Guid.NewGuid();

    [Fact]
    public async Task K3_iki_modulun_outbox_i_da_yayinlanir()
    {
        using var factory = new OutboxFactory();
        using var client = factory.CreateClient();

        // Son-kayit-kazanir olsaydi tek dispatcher olurdu (K4: uc publisher).
        var dispatchers = factory.Services.GetServices<IHostedService>()
            .OfType<OutboxDispatcher>()
            .ToArray();

        Assert.Equal(3, dispatchers.Length);

        foreach (var dispatcher in dispatchers)
        {
            await dispatcher.RunOnceAsync(CancellationToken.None);
        }

        var catalogTransport = factory.CatalogTransport;
        var bookingTransport = factory.BookingTransport;

        var catalogMessage = Assert.Single(catalogTransport.Published);
        Assert.Equal("item.upserted", catalogMessage.Type);

        var bookingMessage = Assert.Single(bookingTransport.Published);
        Assert.Equal("booking.created", bookingMessage.Type);

        var paymentMessage = Assert.Single(factory.PaymentTransport.Published);
        Assert.Equal("payment.captured", paymentMessage.Type);

        // MarkPublished her kaynakta kendi satiri icin cagrildi.
        Assert.Equal(CatalogEventId, Assert.Single(factory.CatalogSource.PublishedEventIds));
        Assert.Equal(BookingEventId, Assert.Single(factory.BookingSource.PublishedEventIds));
        Assert.Equal(PaymentEventId, Assert.Single(factory.PaymentSource.PublishedEventIds));
    }

    /// <summary>Altyapisiz host: Catalog + Availability (Booking bagimliligi) + Booking modulleri.</summary>
    public sealed class OutboxFactory : WebApplicationFactory<Program>
    {
        public OutboxFactory()
        {
            CatalogSource = new FakeSource(CatalogEventId, "item.upserted");
            BookingSource = new FakeSource(BookingEventId, "booking.created");
            PaymentSource = new FakeSource(PaymentEventId, "payment.captured");
            CatalogTransport = new FakeTransport();
            BookingTransport = new FakeTransport();
            PaymentTransport = new FakeTransport();

            using var client = CreateClient();

            var modules = Services.GetRequiredService<ModuleRegistry>().Loaded;
            Assert.Equal(["Catalog", "Availability", "Booking", "Payment"], modules);
        }

        public FakeSource CatalogSource { get; }

        public FakeSource BookingSource { get; }

        public FakeSource PaymentSource { get; }

        public FakeTransport CatalogTransport { get; }

        public FakeTransport BookingTransport { get; }

        public FakeTransport PaymentTransport { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Modul secimi Program'in Add asamasinda okunur → UseSetting (ConfigureAppConfiguration gec kalir).
            builder.UseSetting("Modules:Enabled:0", "Catalog");
            builder.UseSetting("Modules:Enabled:1", "Availability");
            builder.UseSetting("Modules:Enabled:2", "Booking");
            builder.UseSetting("Modules:Enabled:3", "Payment");

            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Outbox:Enabled"] = "false",
                    ["CatalogSeed:Enabled"] = "false",
                    ["Reaper:Enabled"] = "false",
                    ["Refunds:Reaper:Enabled"] = "false",
                    ["Payments:Mode"] = "inprocess",
                    ["Payments:TimeoutSeconds"] = "5",
                    // Booking inprocess Map doğrulaması Payment DbContext'ini çözebilmeli.
                    ["ConnectionStrings:Payment"] = "Host=127.0.0.1;Port=1;Database=payment;Username=p;Password=p;Timeout=1",
                }));

            builder.ConfigureTestServices(services =>
            {
                // Modulun kaydettigi keyed kaynak/tasimalari test ciftleriyle degistir.
                ReplaceKeyed<IOutboxSource>(services, CatalogKey, CatalogSource);
                ReplaceKeyed<IOutboxSource>(services, BookingKey, BookingSource);
                ReplaceKeyed<IOutboxSource>(services, PaymentKey, PaymentSource);
                ReplaceKeyed<IOutboxTransport>(services, CatalogKey, CatalogTransport);
                ReplaceKeyed<IOutboxTransport>(services, BookingKey, BookingTransport);
                ReplaceKeyed<IOutboxTransport>(services, PaymentKey, PaymentTransport);
            });
        }

        private static void ReplaceKeyed<TService>(IServiceCollection services, string key, TService instance)
            where TService : class
        {
            var existing = services
                .Where(descriptor => descriptor.ServiceType == typeof(TService)
                    && string.Equals(descriptor.ServiceKey as string, key, StringComparison.Ordinal))
                .ToList();

            foreach (var descriptor in existing)
            {
                services.Remove(descriptor);
            }

            services.AddKeyedSingleton<TService>(key, instance);
        }
    }

    public sealed class FakeSource(Guid eventId, string type) : IOutboxSource
    {
        public ConcurrentBag<Guid> PublishedEventIds { get; } = [];

        public Task<IReadOnlyList<Kirala.Messaging.Outbox.OutboxMessage>> ReadBatchAsync(
            int batchSize,
            CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Kirala.Messaging.Outbox.OutboxMessage>>(
            [
                new(eventId, type, "{}", DateTimeOffset.UnixEpoch, 0),
            ]);

        public Task MarkPublishedAsync(
            IReadOnlyCollection<Guid> eventIds,
            DateTimeOffset publishedAt,
            CancellationToken cancellationToken)
        {
            foreach (var id in eventIds)
            {
                PublishedEventIds.Add(id);
            }

            return Task.CompletedTask;
        }

        public Task RecordFailureAsync(Guid eventId, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    public sealed class FakeTransport : IOutboxTransport
    {
        public ConcurrentBag<(string Type, string Payload)> Published { get; } = [];

        public Task PublishAsync(string type, string payloadJson, CancellationToken cancellationToken)
        {
            Published.Add((type, payloadJson));
            return Task.CompletedTask;
        }
    }
}
