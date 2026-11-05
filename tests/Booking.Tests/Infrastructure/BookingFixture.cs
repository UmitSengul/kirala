using Booking.Api.Booking;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Booking.Api.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
        services.AddSingleton<OutboxMetrics>();

        return services.BuildServiceProvider();
    }
}

/// <summary>Koleksiyon fixture'ı: test sınıfları paralel değil, tek veritabanı üzerinde sırayla koşar.</summary>
[CollectionDefinition("booking-db")]
public sealed class BookingCollection : ICollectionFixture<BookingFixture>
{
}
