using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Availability.Api.Data;

/// <summary>Sadece tasarım zamanı (dotnet ef). Uygulama bağlantı dizesini konfigürasyondan okur.</summary>
public sealed class AvailabilityDbContextFactory : IDesignTimeDbContextFactory<AvailabilityDbContext>
{
    private const string Fallback =
        "Host=localhost;Port=5432;Database=availability;Username=availability;Password=availability_dev";

    public AvailabilityDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Availability")
            ?? Fallback;

        var options = new DbContextOptionsBuilder<AvailabilityDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AvailabilityDbContext(options);
    }
}
