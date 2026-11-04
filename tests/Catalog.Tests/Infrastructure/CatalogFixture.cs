namespace Catalog.Tests.Infrastructure;

/// <summary>Bir test sınıfı boyunca tek geçici veritabanı ve tek API host'u.</summary>
public sealed class CatalogFixture : IAsyncLifetime
{
    private CatalogApiFactory _factory = null!;

    public CatalogDatabase Database { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Database = await CatalogDatabase.StartAsync();
        _factory = new CatalogApiFactory(Database.ConnectionString);
        Client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
        await Database.DisposeAsync();
    }
}
