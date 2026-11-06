using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Payment.Api.Data;
using Payment.Api.Outbox;
using Payment.Api.Payments;
using Kirala.Messaging.Outbox;
using PaymentOutboxMetrics = Payment.Api.Outbox.OutboxMetrics;
using SharedOutboxMetrics = Kirala.Messaging.Outbox.OutboxMetrics;
using Payment.Api.Providers;

namespace Payment.Tests.Infrastructure;

/// <summary>Tüm Payment testleri tek geçici veritabanını ve tek zaman tabanını paylaşır.</summary>
public sealed class PaymentFixture : IAsyncLifetime
{
    /// <summary>Testlerin başlangıç anı; her test kendi <see cref="FakeTimeProvider"/>'ını bundan üretir.</summary>
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public PaymentDatabase Database { get; private set; } = null!;

    public async Task InitializeAsync() => Database = await PaymentDatabase.StartAsync();

    public async Task DisposeAsync() => await Database.DisposeAsync();

    public FakeTimeProvider CreateClock() => new(Now);

    public PaymentDbContext CreateDbContext() => Database.CreateDbContext();

    public PaymentApiFactory CreateFactory(
        string environment = "Development",
        string mode = "simulated",
        IPaymentProvider? provider = null,
        bool anonymous = false)
        => new(Database.ConnectionString, environment, mode, provider, anonymous);

    /// <summary>AC-12 için: her göreve ayrı DI scope'u ve ayrı <see cref="PaymentDbContext"/>.</summary>
    public ServiceProvider BuildServiceProvider(TimeProvider timeProvider, IPaymentProvider provider)
    {
        var services = new ServiceCollection();

        services.AddDbContext<PaymentDbContext>(options => options.UseNpgsql(Database.ConnectionString));
        services.AddScoped<PaymentService>();
        services.AddSingleton(timeProvider);
        services.AddSingleton(provider);
        services.AddSingleton<ILogger<PaymentService>>(NullLogger<PaymentService>.Instance);

        return services.BuildServiceProvider();
    }

    /// <summary>Outbox yayıncısı testleri: gerçek DB + fake transport, arka plan döngüsü kapalı.</summary>
    public ServiceProvider BuildOutboxServiceProvider(
        TimeProvider timeProvider,
        IOutboxTransport transport,
        OutboxOptions? options = null)
    {
        var services = new ServiceCollection();

        services.AddMetrics();
        services.AddDbContext<PaymentDbContext>(db => db.UseNpgsql(Database.ConnectionString));
        services.AddSingleton(timeProvider);
        services.AddSingleton(transport);
        services.AddSingleton<IOptions<OutboxOptions>>(Options.Create(options ?? new OutboxOptions
        {
            Enabled = false,
            PollIntervalSeconds = 1,
            BatchSize = 1000,
        }));
        services.AddSingleton<PaymentOutboxMetrics>();
        services.AddSingleton<SharedOutboxMetrics>(provider => provider.GetRequiredService<PaymentOutboxMetrics>());
        services.AddScoped<IOutboxSource, PaymentOutboxSource>();
        services.AddSingleton<ILogger<OutboxDispatcher>>(NullLogger<OutboxDispatcher>.Instance);
        services.AddSingleton<OutboxDispatcher>();

        return services.BuildServiceProvider();
    }
}

/// <summary>Koleksiyon fixture'ı: test sınıfları paralel değil, tek veritabanı üzerinde sırayla koşar.</summary>
[CollectionDefinition("payment-db")]
public sealed class PaymentCollection : ICollectionFixture<PaymentFixture>
{
}
