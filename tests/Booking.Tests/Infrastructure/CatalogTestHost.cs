extern alias catalogapi;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-14 için **gerçek** Catalog servisi: in-process <see cref="WebApplicationFactory{TEntryPoint}"/>
/// + kendi geçici veritabanı (<c>catalog_test_*</c>). Migration tohum verisini de yazar; istemci
/// gerçek HTTP hattından (TestServer handler) geçer.
/// </summary>
public sealed class CatalogTestHost : IAsyncDisposable
{
    private readonly TempDatabase _database;
    private readonly WebApplicationFactory<catalogapi::Program> _factory;

    private CatalogTestHost(TempDatabase database)
    {
        _database = database;
        _factory = new WebApplicationFactory<catalogapi::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Catalog"] = database.ConnectionString,
                }));
        });

        Client = _factory.CreateClient();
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
        var options = new DbContextOptionsBuilder<catalogapi::Catalog.Api.Data.CatalogDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new catalogapi::Catalog.Api.Data.CatalogDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
