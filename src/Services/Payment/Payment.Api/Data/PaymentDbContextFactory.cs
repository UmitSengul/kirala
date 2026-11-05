using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Payment.Api.Data;

/// <summary>Sadece tasarım zamanı (dotnet ef). Uygulama bağlantı dizesini konfigürasyondan okur.</summary>
public sealed class PaymentDbContextFactory : IDesignTimeDbContextFactory<PaymentDbContext>
{
    private const string Fallback =
        "Host=localhost;Port=5432;Database=payment;Username=payment;Password=payment_dev";

    public PaymentDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Payment")
            ?? Fallback;

        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new PaymentDbContext(options);
    }
}
