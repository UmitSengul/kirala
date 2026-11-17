extern alias hostapi;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-14 için **gerçek** Catalog servisi: in-process <see cref="WebApplicationFactory{TEntryPoint}"/>
/// + kendi geçici veritabanı (<c>catalog_test_*</c>). Migration tohum verisini de yazar; istemci
/// gerçek HTTP hattından (TestServer handler) geçer.
/// <para>
/// K1: Catalog artık <c>Catalog.Module</c>; entry point <c>Kirala.Host</c>'tur ve yalnız Catalog
/// modülü açılır (<c>Modules:Enabled</c>). Açılışta <c>/health/ready</c> modül kapısı doğrulanır.
/// </para>
/// </summary>
public sealed class CatalogTestHost : IAsyncDisposable
{
    private readonly TempDatabase _database;
    private readonly WebApplicationFactory<hostapi::Program> _factory;

    private CatalogTestHost(TempDatabase database)
    {
        _database = database;
        _factory = new WebApplicationFactory<hostapi::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Modules:Enabled:0", "Catalog");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Catalog"] = database.ConnectionString,
                }));
        });

        Client = _factory.CreateClient();
        ModuleGate.AssertLoaded(Client, "Catalog");
    }

    public HttpClient Client { get; }

    public string ConnectionString => _database.ConnectionString;

    public static async Task<CatalogTestHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var database = await TempDatabase.CreateAsync("catalog", cancellationToken);
        await MigrateAsync(database.ConnectionString, cancellationToken);

        return new CatalogTestHost(database);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<Catalog.Api.Data.CatalogDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new Catalog.Api.Data.CatalogDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
