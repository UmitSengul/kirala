using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Settlement.Api.Data;

/// <summary>Sadece tasarım zamanı (dotnet ef). Uygulama bağlantı dizesini konfigürasyondan okur.</summary>
public sealed class SettlementDbContextFactory : IDesignTimeDbContextFactory<SettlementDbContext>
{
    private const string Fallback =
        "Host=localhost;Port=5432;Database=settlement;Username=settlement;Password=settlement_dev";

    public SettlementDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Settlement")
            ?? Fallback;

        var options = new DbContextOptionsBuilder<SettlementDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new SettlementDbContext(options);
    }
}
