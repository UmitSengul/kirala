using Availability.Api;
using Availability.Api.Availability;
using Availability.Api.Data;
using Kirala.Contracts.Availability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Availability.Tests.Infrastructure;

/// <summary>Tüm Availability testleri tek geçici veritabanını ve tek zaman tabanını paylaşır.</summary>
public sealed class AvailabilityFixture : IAsyncLifetime
{
    /// <summary>Testlerin başlangıç anı; her test kendi <see cref="FakeTimeProvider"/>'ını bundan üretir.</summary>
    public static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public AvailabilityDatabase Database { get; private set; } = null!;

    public async Task InitializeAsync() => Database = await AvailabilityDatabase.StartAsync();

    public async Task DisposeAsync() => await Database.DisposeAsync();

    public FakeTimeProvider CreateClock() => new(Now);

    public AvailabilityDbContext CreateDbContext() => Database.CreateDbContext();

    /// <summary>K3: süreç içi sözleşme (adapter + HoldService) — her çağrı için taze DbContext.</summary>
    public IAvailabilityService CreateAvailabilityService(TimeProvider timeProvider)
        => new AvailabilityServiceAdapter(new HoldService(CreateDbContext(), timeProvider));

    /// <summary>AC-4 için: her göreve ayrı DI scope'u ve ayrı <see cref="AvailabilityDbContext"/>.</summary>
    public ServiceProvider BuildServiceProvider(TimeProvider timeProvider)
    {
        var services = new ServiceCollection();

        services.AddDbContext<AvailabilityDbContext>(
            options => options.UseNpgsql(Database.ConnectionString));
        services.AddScoped<HoldService>();
        services.AddSingleton(timeProvider);

        return services.BuildServiceProvider();
    }
}

/// <summary>Koleksiyon fixture'ı: test sınıfları paralel değil, tek veritabanı üzerinde sırayla koşar.</summary>
[CollectionDefinition("availability-db")]
public sealed class AvailabilityCollection : ICollectionFixture<AvailabilityFixture>
{
}
