using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Booking.Api.Outbox;
using Booking.Api.Reaper;
using Grpc.Net.Client;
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
builder.Services.AddScoped<BookingService>();

// P3b outbox yayıncısı (D-P3b-6): Outbox:Enabled=false iken arka plan döngüsü çalışmaz.
// Test host'ları bunu kullanır; testler OutboxDispatcher.RunOnceAsync'i doğrudan çağırır.
builder.Services.AddMetrics();
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
builder.Services.AddSingleton<IOutboxTransport, RabbitMqOutboxTransport>();
builder.Services.AddSingleton<OutboxMetrics>();
builder.Services.AddHostedService<OutboxDispatcher>();

// D-P3-3: mod host kurulurken (Build sonrası, ilk istekten önce) doğrulanır.
builder.Services.AddSingleton<IPaymentGateway>(services => PaymentGatewayFactory.Create(
    services.GetRequiredService<IConfiguration>(),
    services.GetRequiredService<IHostEnvironment>()));

// P3-A2 gerçek istemciler. D-P3-10 zaman bütçeleri: Catalog 3 sn, Availability 2 sn (çağrı başına).
// Taban adresler yapılandırılmamışsa yerel varsayılana düşer; compose/Development açar.
builder.Services.AddHttpClient<ICatalogClient, CatalogHttpClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Catalog:BaseUrl"] ?? "http://localhost:8080";

    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(3);
});

builder.Services.AddSingleton<GrpcChannel>(services =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var address = configuration["Availability:GrpcAddress"] ?? "http://localhost:5081";

    return GrpcChannel.ForAddress(address);
});
builder.Services.AddSingleton<IAvailabilityGateway, AvailabilityGrpcGateway>();

// P3b-B reaper (D-P3b-4/6): Reaper:Enabled=false iken arka plan döngüsü çalışmaz.
// Test host'ları bunu kullanır; testler PendingBookingReaper.RunOnceAsync'i doğrudan çağırır.
builder.Services.Configure<ReaperOptions>(builder.Configuration.GetSection(ReaperOptions.SectionName));
builder.Services.AddSingleton<PendingBookingReaper>();
builder.Services.AddHostedService<PendingBookingReaperService>();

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
app.MapBookingEndpoints();

app.Run();

public partial class Program { }
