using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Bağlantı dizesi ilk istekte okunur; böylece testler host'u kendi veritabanına yönlendirebilir.
builder.Services.AddDbContext<BookingDbContext>((services, options) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var connectionString = configuration.GetConnectionString("Booking")
        ?? throw new InvalidOperationException("ConnectionStrings:Booking tanımlı değil.");

    options.UseNpgsql(connectionString);
});

builder.Services.AddSingleton(TimeProvider.System);

// D-P3-3: mod host kurulurken (Build sonrası, ilk istekten önce) doğrulanır.
builder.Services.AddSingleton<IPaymentGateway>(services => PaymentGatewayFactory.Create(
    services.GetRequiredService<IConfiguration>(),
    services.GetRequiredService<IHostEnvironment>()));

// NOT: ICatalogClient ve IAvailabilityGateway gerçek istemcileri A2'de eklenir.
// Bu paket HTTP yüzeyi ve gerçek dış istemci yazmaz (port + test fake'i).
var app = builder.Build();

// Validation must run before the server starts; invalid mode fails startup, not the first request.
app.Services.GetRequiredService<IPaymentGateway>();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<BookingDbContext>().Database.Migrate();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program { }
