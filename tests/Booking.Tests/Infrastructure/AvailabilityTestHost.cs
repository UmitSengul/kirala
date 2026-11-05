extern alias availabilityapi;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-15 için **gerçek** Availability servisi: in-process
/// <see cref="WebApplicationFactory{TEntryPoint}"/> + kendi geçici veritabanı
/// (<c>availability_test_*</c>). gRPC çağrıları <see cref="Server"/> üzerinden gerçek kanalla yapılır.
/// </summary>
public sealed class AvailabilityTestHost : IAsyncDisposable
{
    private readonly TempDatabase _database;
    private readonly WebApplicationFactory<availabilityapi::Program> _factory;

    private AvailabilityTestHost(TempDatabase database)
    {
        _database = database;
        _factory = new WebApplicationFactory<availabilityapi::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Availability"] = database.ConnectionString,
                }));
        });
    }

    /// <summary>Gerçek gRPC sunucusunun TestServer'ı; <c>CreateHandler()</c> kanal için kullanılır.</summary>
    public TestServer Server => _factory.Server;

    public string ConnectionString => _database.ConnectionString;

    public static async Task<AvailabilityTestHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var database = await TempDatabase.CreateAsync("availability", cancellationToken);
        await MigrateAsync(database.ConnectionString, cancellationToken);

        return new AvailabilityTestHost(database);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<availabilityapi::Availability.Api.Data.AvailabilityDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new availabilityapi::Availability.Api.Data.AvailabilityDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
