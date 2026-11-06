using Booking.Api.Booking;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Booking.Api.Outbox;
using Booking.Api.Reaper;
using Kirala.Messaging.Outbox;
using BookingOutboxMetrics = Booking.Api.Outbox.OutboxMetrics;
using SharedOutboxMetrics = Kirala.Messaging.Outbox.OutboxMetrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Booking.Tests.Infrastructure;

/// <summary>Tüm Booking testleri tek geçici veritabanını ve tek zaman tabanını paylaşır.</summary>
public sealed class BookingFixture : IAsyncLifetime
{
    /// <summary>Testlerin başlangıç anı; her test kendi <see cref="FakeTimeProvider"/>'ını bundan üretir.</summary>
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public BookingDatabase Database { get; private set; } = null!;

    public async Task InitializeAsync() => Database = await BookingDatabase.StartAsync();

    public async Task DisposeAsync() => await Database.DisposeAsync();

    public FakeTimeProvider CreateClock() => new(Now);

    public BookingDbContext CreateDbContext() => Database.CreateDbContext();

    public BookingService CreateService(
        BookingDbContext db,
        TimeProvider timeProvider,
        ICatalogClient catalog,
        IAvailabilityGateway availability,
        IPaymentGateway payment) =>
        new(db, timeProvider, catalog, availability, payment, NullLogger<BookingService>.Instance);

    /// <summary>AC-4 için: her göreve ayrı DI scope'u ve ayrı <see cref="BookingDbContext"/>.</summary>
    public ServiceProvider BuildServiceProvider(
        TimeProvider timeProvider,
        ICatalogClient catalog,
        IAvailabilityGateway availability,
        IPaymentGateway payment)
    {
        var services = new ServiceCollection();

        services.AddDbContext<BookingDbContext>(options => options.UseNpgsql(Database.ConnectionString));
        services.AddScoped<BookingService>();
        services.AddSingleton(timeProvider);
        services.AddSingleton(catalog);
        services.AddSingleton(availability);
        services.AddSingleton(payment);
        services.AddSingleton<ILogger<BookingService>>(NullLogger<BookingService>.Instance);

        return services.BuildServiceProvider();
    }

    /// <summary>AC-1/2/3/8/10: outbox testleri için taze DbContext scope'u + metrik altyapısı.</summary>
    public ServiceProvider BuildOutboxServiceProvider(TimeProvider timeProvider)
    {
        var services = new ServiceCollection();

        services.AddMetrics();
        services.AddDbContext<BookingDbContext>(options => options.UseNpgsql(Database.ConnectionString));
        services.AddSingleton(timeProvider);
        services.AddSingleton<BookingOutboxMetrics>();
        services.AddSingleton<SharedOutboxMetrics>(provider => provider.GetRequiredService<BookingOutboxMetrics>());
        services.AddScoped<IOutboxSource, BookingOutboxSource>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// P3b-B reaper testleri: gerçek DB + fake Availability/Payment + <c>Reaper:Enabled=false</c>.
    /// Testler <see cref="Booking.Api.Reaper.PendingBookingReaper.RunOnceAsync"/>'i doğrudan çağırır.
    /// </summary>
    public ServiceProvider BuildReaperServiceProvider(
        TimeProvider timeProvider,
        IAvailabilityGateway availability,
        IPaymentGateway payment,
        ReaperOptions? options = null)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddDbContext<BookingDbContext>(db => db.UseNpgsql(Database.ConnectionString));
        services.AddSingleton(timeProvider);
        services.AddSingleton(availability);
        services.AddSingleton(payment);
        services.AddSingleton<IOptions<ReaperOptions>>(Options.Create(options ?? new ReaperOptions
        {
            Enabled = false,
            PendingTimeoutMinutes = 10,
            BatchSize = 50,
        }));
        services.AddSingleton<PendingBookingReaper>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// P18 (AC-2/3/4): iade kuyruğu reaper'ı için gerçek DB + fake Payment + <c>Enabled=false</c>.
    /// Testler <see cref="RefundReaper.RunOnceAsync"/>'i doğrudan çağırır; log gerekirse provider verilir.
    /// </summary>
    public ServiceProvider BuildRefundReaperServiceProvider(
        TimeProvider timeProvider,
        IPaymentGateway payment,
        RefundReaperOptions? options = null,
        ILoggerProvider? loggerProvider = null)
    {
        var services = new ServiceCollection();

        services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Trace);

            if (loggerProvider is not null)
            {
                logging.AddProvider(loggerProvider);
            }
        });
        services.AddDbContext<BookingDbContext>(db => db.UseNpgsql(Database.ConnectionString));
        services.AddSingleton(timeProvider);
        services.AddSingleton(payment);
        services.AddSingleton<IOptions<RefundReaperOptions>>(Options.Create(options ?? new RefundReaperOptions
        {
            Enabled = false,
            BatchSize = 20,
            MaxAttempts = 10,
            BaseDelaySeconds = 30,
            MaxDelaySeconds = 3600,
        }));
        services.AddSingleton<RefundReaper>();

        return services.BuildServiceProvider();
    }
}

/// <summary>Koleksiyon fixture'ı: test sınıfları paralel değil, tek veritabanı üzerinde sırayla koşar.</summary>
[CollectionDefinition("booking-db")]
public sealed class BookingCollection : ICollectionFixture<BookingFixture>
{
}
