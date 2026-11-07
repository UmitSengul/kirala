using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Catalog.Tests.Infrastructure;

/// <summary>
/// Bir test sınıfı boyunca tek geçici veritabanı, tek API host'u ve ilerletilebilir saat.
/// P20-A satıcı testleri <see cref="CatalogFixture"/> yerine bunu kullanır: create/update/delete
/// zaman damgaları deterministik olmalı (AC-6/AC-7).
/// </summary>
public sealed class VendorFixture : IAsyncLifetime
{
    private CatalogApiFactory _factory = null!;

    public CatalogDatabase Database { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public ManualCatalogTimeProvider Clock { get; } =
        new(new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero));

    public async Task InitializeAsync()
    {
        Database = await CatalogDatabase.StartAsync();
        _factory = new CatalogApiFactory(Database.ConnectionString, Clock);
        Client = _factory.CreateClient();
    }

    /// <summary>AC-3: aynı veritabanına bakan, outbox INSERT'ini patlatan ayrı host.</summary>
    public CatalogApiFactory CreateInterceptingFactory(DbCommandInterceptor interceptor) =>
        new(Database.ConnectionString, Clock, interceptor);

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
        await Database.DisposeAsync();
    }
}
