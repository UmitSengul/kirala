using Availability.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// K3: Booking → Availability süreç içi olduğu için Availability "host"u yoktur; testler yalnız
/// geçici veritabanını paylaşır. Booking host'u <c>ConnectionStrings:Availability</c> ile buraya
/// yönlendirilir; gerçek <c>AvailabilityServiceAdapter</c> bu şemayı kullanır.
/// </summary>
public sealed class AvailabilityTestDatabase : IAsyncDisposable
{
    private readonly TempDatabase _database;

    private AvailabilityTestDatabase(TempDatabase database) => _database = database;

    public string ConnectionString => _database.ConnectionString;

    public static async Task<AvailabilityTestDatabase> StartAsync(CancellationToken cancellationToken = default)
    {
        var database = await TempDatabase.CreateAsync("availability", cancellationToken);

        var options = new DbContextOptionsBuilder<AvailabilityDbContext>()
            .UseNpgsql(database.ConnectionString)
            .Options;

        await using var db = new AvailabilityDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);

        return new AvailabilityTestDatabase(database);
    }

    public ValueTask DisposeAsync() => _database.DisposeAsync();
}
