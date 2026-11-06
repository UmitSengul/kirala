using Kirala.Auth;
using Booking.Api.Auth.Client;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Booking.Api.Transport;
using System.Net.Http;
using Booking.Api.Outbox;
using Booking.Api.Reaper;
using Kirala.Messaging.Outbox;
using BookingOutboxMetrics = Booking.Api.Outbox.OutboxMetrics;
using SharedOutboxMetrics = Kirala.Messaging.Outbox.OutboxMetrics;
using Grpc.Net.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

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

// P6-A (D-P6-1/3/4): Bearer JWT doğrulaması; kimlik yalnız token sub'ından gelir.
builder.Services.AddKiralaAuth();

// P3b outbox yayıncısı (D-P3b-6): Outbox:Enabled=false iken arka plan döngüsü çalışmaz.
// Test host'ları bunu kullanır; testler OutboxDispatcher.RunOnceAsync'i doğrudan çağırır.
builder.Services.AddMetrics();
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
builder.Services.PostConfigure<OutboxOptions>(options => options.ConnectionName = "booking-outbox");
builder.Services.AddSingleton<BookingOutboxMetrics>();
builder.Services.AddSingleton<SharedOutboxMetrics>(services => services.GetRequiredService<BookingOutboxMetrics>());
builder.Services.AddSingleton<IOutboxTransport, RabbitMqOutboxTransport>();
builder.Services.AddScoped<IOutboxSource, BookingOutboxSource>();
builder.Services.AddHostedService<OutboxDispatcher>();

// P6-C1 (D-P6C-4/5): servis token'ı. Token endpoint 2 sn bütçeli ayrı istemci; token
// her Payment isteğinde DelegatingHandler ile eklenir. Sağlayıcı secret'ı yalnız env'den okur.
builder.Services.AddSingleton<IServiceTokenProvider, KeycloakServiceTokenProvider>();
builder.Services.AddHttpClient(
    KeycloakServiceTokenProvider.HttpClientName,
    client => client.Timeout = TimeSpan.FromSeconds(2));

// D-P5-4/D-P5-8: Payment HTTP istemcisi. Mod, test yapılandırması da görülsün diye
// Build sonrası (ilk çözümlemede) okunur; gerçek modda bu istemci seçilir.
builder.Services.AddHttpClient<IPaymentGateway, PaymentHttpClient>(
        PaymentHttpClient.HttpClientName,
        (services, client) =>
        {
            var configuration = services.GetRequiredService<IConfiguration>();
            var baseUrl = configuration["Payment:BaseUrl"];

            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                throw new InvalidOperationException("Payment:BaseUrl tanımlı değil.");
            }

            client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
            // D-P5-4: iç çağrı zaman aşımı 5 sn; 5xx/timeout → payment.unavailable.
            client.Timeout = TimeSpan.FromSeconds(5);
        })
    // P6-C1 (D-P6C-5): token'ı yalnız bu istemciye ekle; iş kodu ve 5 sn bütçe değişmez.
    .AddHttpMessageHandler(services => new ServiceTokenHandler(
        services.GetRequiredService<IServiceTokenProvider>()))
    // P8-B (D-P8B-3/4): Payment iç hattı TLS. Primary handler yalnız `Payment:CaPath` dev CA'sına
    // güvenir; sistem kökleri ve insecure kabul yok. CA yok/bozuksa startup çökmez; ilk çağrı
    // payment.unavailable (503) olur ve payment.tls.ca_missing / ca_invalid bir kez loglanır.
    .ConfigurePrimaryHttpMessageHandler(services =>
        PaymentTls.CreateHandler(
            services.GetRequiredService<IConfiguration>(),
            services.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Booking.Api.Transport.PaymentTls")));

builder.Services.AddSingleton<IPaymentGateway>(services =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var environment = services.GetRequiredService<IHostEnvironment>();
    var mode = PaymentGatewayFactory.ResolveMode(configuration, environment);

    if (mode != PaymentGatewayFactory.RealMode)
    {
        return PaymentGatewayFactory.Create(configuration, environment);
    }

    return new PaymentHttpClient(
        services.GetRequiredService<IHttpClientFactory>().CreateClient(PaymentHttpClient.HttpClientName),
        services.GetRequiredService<ILogger<PaymentHttpClient>>());
});

// P3-A2 gerçek istemciler. D-P3-10 zaman bütçeleri: Catalog 3 sn, Availability 2 sn (çağrı başına).
// Taban adresler yapılandırılmamışsa yerel varsayılana düşer; compose/Development açar.
builder.Services.AddHttpClient<ICatalogClient, CatalogHttpClient>((services, client) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["Catalog:BaseUrl"] ?? "http://localhost:8080";

    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(3);
});

// P6-C2 (D-P6C-14) / P8-A (D-P8-3 rev 2): gRPC kanalı singleton; her çağrıda servis token'ı
// CallCredentials ile eklenir. Taşıma TLS'tir; özel CA doğrulaması kanal içinde (SocketsHttpHandler)
// kurulur. CA dosyası yoksa startup çökmez: ilk çağrı `availability.unavailable` + tek seferlik
// `availability.tls.ca_missing` log'u üretir (D-P8-4). Token sağlayıcısı kanal dışında olduğu için
// yenileme çağrı başına görünür; eksik istemci ayarı `auth.service_client_missing` ile raporlanır.
builder.Services.AddSingleton<GrpcChannel>(services =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var address = configuration["Availability:GrpcAddress"] ?? "https://availability:8081";
    var caPath = configuration["Availability:Grpc:CaPath"] ?? "/certs/ca.crt";
    var logger = services.GetRequiredService<ILoggerFactory>()
        .CreateLogger("Booking.Api.Booking.Clients.AvailabilityGrpcChannel");

    return AvailabilityGrpcChannel.Create(
        address,
        services.GetRequiredService<IServiceTokenProvider>(),
        caPath,
        logger);
});
builder.Services.AddSingleton<IAvailabilityGateway, AvailabilityGrpcGateway>();

// P3b-B reaper (D-P3b-4/6): Reaper:Enabled=false iken arka plan döngüsü çalışmaz.
// Test host'ları bunu kullanır; testler PendingBookingReaper.RunOnceAsync'i doğrudan çağırır.
builder.Services.Configure<ReaperOptions>(builder.Configuration.GetSection(ReaperOptions.SectionName));
builder.Services.AddSingleton<PendingBookingReaper>();
builder.Services.AddHostedService<PendingBookingReaperService>();

// P18 (D-P18-3): dayanıklı iade kuyruğu reaper'ı. Refunds:Reaper:Enabled=false (env
// Refunds__Reaper__Enabled) iken döngü çalışmaz; testler RefundReaper.RunOnceAsync'i doğrudan çağırır.
builder.Services.Configure<RefundReaperOptions>(
    builder.Configuration.GetSection(RefundReaperOptions.SectionName));
builder.Services.AddSingleton<RefundReaper>();
builder.Services.AddHostedService<RefundReaperService>();

var app = builder.Build();

// P6-A: Auth yapılandırması da startup'ta doğrulanır; test imza anahtarı üretimde host'u durdurur.
AuthSetup.ValidateConfiguration(app.Configuration, app.Environment);

// P6-C1 (D-P6C-4): gerçek modda servis istemcisi ayarları eksikse host açılmaz (secret env'den).
if (PaymentGatewayFactory.ResolveMode(app.Configuration, app.Environment) == PaymentGatewayFactory.RealMode)
{
    ServiceClientOptions.ReadRequired(app.Configuration, ServiceTokenHandler.DefaultClientName);
}

// Validation must run before the server starts; invalid mode fails startup, not the first request.
app.Services.GetRequiredService<IPaymentGateway>();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<BookingDbContext>().Database.Migrate();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapBookingEndpoints();

app.Run();

public partial class Program { }
