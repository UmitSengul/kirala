using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Booking.Api.Data;

/// <summary>Sadece tasarım zamanı (dotnet ef). Uygulama bağlantı dizesini konfigürasyondan okur.</summary>
public sealed class BookingDbContextFactory : IDesignTimeDbContextFactory<BookingDbContext>
{
    private const string Fallback =
        "Host=localhost;Port=5432;Database=booking;Username=booking;Password=booking_dev";

    public BookingDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Booking")
            ?? Fallback;

        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new BookingDbContext(options);
    }
}
