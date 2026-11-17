using System.Diagnostics.Metrics;
using System.Net.Http;
using Booking.Api.Auth.Client;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Booking.Api.Outbox;
using Booking.Api.Reaper;
using Kirala.Messaging.Outbox;
using BookingOutboxMetrics = Booking.Api.Outbox.OutboxMetrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Booking.Api;

/// <summary>
/// K3: eski <c>Booking.Api</c> sürecinin modül karşılığı. Host tek süreç/tek port çalıştırır.
/// <para>
/// K3 kapsamı: Booking → Availability **süreç içi** (<c>IAvailabilityService</c>), gRPC ve mTLS
/// istemci kodu kaldırıldı; outbox yayıncısı ve reaper'lar host içinde modül başına çalışır.
/// Booking → Payment hâlâ HTTP'dir; <c>InProcessPaymentGateway</c> K4'te (Payment modülü gelince).
/// </para>
/// </summary>
public static class BookingModule
{
    public const string Name = "Booking";

    /// <summary>Booking HTTP yüzeyinin audience'ı (Catalog ile aynı; host ValidAudiences'ına katılır).</summary>
    public const string Audience = "kirala-api";

    /// <summary>K3: tek host'ta modül başına outbox publisher; keyed kaynak/taşıma anahtarı.</summary>
    private const string OutboxKey = "booking";

    /// <summary>Bağlantı dizesi ilk istekte okunur; testler host'u kendi veritabanına yönlendirebilir.</summary>
    public static IServiceCollection AddBooking(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<BookingDbContext>((provider, options) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Booking")
                ?? throw new InvalidOperationException("ConnectionStrings:Booking tanımlı değil.");

            options.UseNpgsql(connectionString);
        });

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<BookingService>();

        // P3b outbox (K3): kaynak/taşıma keyed; Catalog ile aynı host'ta iki publisher çakışmaz.
        services.AddMetrics();
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddKeyedScoped<IOutboxSource, BookingOutboxSource>(OutboxKey);
        services.AddKeyedSingleton<IOutboxTransport>(OutboxKey, (provider, _) =>
            new RabbitMqOutboxTransport(
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RabbitMqOutboxTransport>>(),
                provider.GetRequiredService<IOptions<OutboxOptions>>()));
        services.AddSingleton<IHostedService>(provider => new OutboxDispatcher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredKeyedService<IOutboxTransport>(OutboxKey),
            provider.GetRequiredService<IOptions<OutboxOptions>>(),
            new BookingOutboxMetrics(
                provider.GetRequiredService<IMeterFactory>(),
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<TimeProvider>(),
                OutboxKey),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<OutboxDispatcher>>(),
            OutboxKey));

        // P6-C1 (D-P6C-4/5): servis token'ı. Token endpoint 2 sn bütçeli ayrı istemci; token
        // her Payment isteğinde DelegatingHandler ile eklenir. Sağlayıcı secret'ı yalnız env'den okur.
        services.AddSingleton<IServiceTokenProvider, KeycloakServiceTokenProvider>();
        services.AddHttpClient(
            KeycloakServiceTokenProvider.HttpClientName,
            client => client.Timeout = TimeSpan.FromSeconds(2));

        // D-P5-4/D-P5-8: Payment HTTP istemcisi (K3: TLS/CA yok; K4'te süreç içi olacak).
        services.AddHttpClient<IPaymentGateway, PaymentHttpClient>(
                PaymentHttpClient.HttpClientName,
                (provider, client) =>
                {
                    var configuration = provider.GetRequiredService<IConfiguration>();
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
            .AddHttpMessageHandler(provider => new ServiceTokenHandler(
                provider.GetRequiredService<IServiceTokenProvider>()));

        RegisterPaymentGateway(services);

        // P3-A2: Catalog HTTP istemcisi (host içinde 127.0.0.1:8080 self-call; K5'te süreç içi adayı).
        services.AddHttpClient<ICatalogClient, CatalogHttpClient>((provider, client) =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var baseUrl = configuration["Catalog:BaseUrl"] ?? "http://localhost:8080";

            client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
            client.Timeout = TimeSpan.FromSeconds(3);
        });

        // K3: Availability süreç içi; gRPC kanalı/taşıması yok. Gateway singleton + scope-per-call.
        services.AddSingleton<IAvailabilityGateway, InProcessAvailabilityGateway>();

        // P3b-B reaper (D-P3b-4/6): Reaper:Enabled=false iken arka plan döngüsü çalışmaz.
        services.Configure<ReaperOptions>(configuration.GetSection(ReaperOptions.SectionName));
        services.AddSingleton<PendingBookingReaper>();
        services.AddHostedService<PendingBookingReaperService>();

        // P18 (D-P18-3): dayanıklı iade kuyruğu reaper'ı; Refunds:Reaper:Enabled=false ile kapanır.
        services.Configure<RefundReaperOptions>(
            configuration.GetSection(RefundReaperOptions.SectionName));
        services.AddSingleton<RefundReaper>();
        services.AddHostedService<RefundReaperService>();

        return services;
    }

    /// <summary>
    /// Host build'inden sonra: migration, ödeme modu startup doğrulaması ve HTTP uçları.
    /// Sıra: auth doğrulaması host'ta (Program) → bu method → Run.
    /// </summary>
    public static WebApplication MapBooking(this WebApplication app)
    {
        // Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
        if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<BookingDbContext>().Database.Migrate();
        }

        // P6-C1 (D-P6C-4): gerçek modda servis istemcisi ayarları eksikse host açılmaz (secret env'den).
        if (PaymentGatewayFactory.ResolveMode(app.Configuration, app.Environment) == PaymentGatewayFactory.RealMode)
        {
            ServiceClientOptions.ReadRequired(app.Configuration, ServiceTokenHandler.DefaultClientName);
        }

        // Validation must run before the server starts; invalid mode fails startup, not the first request.
        app.Services.GetRequiredService<IPaymentGateway>();

        app.MapBookingEndpoints();

        return app;
    }

    /// <summary>
    /// Payment portu: mod <c>unavailable|fake|real</c>. <c>real</c> HTTP istemcisini (yukarıda kayıtlı
    /// typed client) kullanır; diğer modlar fabrika tarafından üretilir.
    /// </summary>
    private static void RegisterPaymentGateway(IServiceCollection services)
    {
        services.AddSingleton<IPaymentGateway>(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var environment = provider.GetRequiredService<IHostEnvironment>();
            var mode = PaymentGatewayFactory.ResolveMode(configuration, environment);

            if (mode != PaymentGatewayFactory.RealMode)
            {
                return PaymentGatewayFactory.Create(configuration, environment);
            }

            return new PaymentHttpClient(
                provider.GetRequiredService<IHttpClientFactory>().CreateClient(PaymentHttpClient.HttpClientName),
                provider.GetRequiredService<ILogger<PaymentHttpClient>>());
        });
    }
}
