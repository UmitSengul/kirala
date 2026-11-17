using System.Diagnostics.Metrics;
using Kirala.Auth;
using Kirala.Contracts.Payment;
using Kirala.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Payment.Api.Data;
using Payment.Api.Outbox;
using Payment.Api.Payments;
using Payment.Api.Providers;
using PaymentOutboxMetrics = Payment.Api.Outbox.OutboxMetrics;

namespace Payment.Api;

/// <summary>
/// K4: eski <c>Payment.Api</c> sürecinin modül karşılığı. Payment HTTP yüzeyi (dış smoke için) kalır;
/// Booking artık <see cref="IPaymentService"/> üzerinden **süreç içi** çağırır.
/// <para>
/// K4: mTLS Kestrel bloğu kaldırıldı; iç çağrı yok, host yalnız edge arkasında 8080 dinler.
/// Outbox modül başına keyed'dir (catalog/booking/payment aynı host'ta bağımsız yayınlar).
/// </para>
/// </summary>
public static class PaymentModule
{
    public const string Name = "Payment";

    /// <summary>Payment HTTP yüzeyinin / önceki servis kimliğinin audience'ı (sözleşme sabiti).</summary>
    public const string Audience = "payment-api";

    /// <summary>K4: modül başına outbox publisher; keyed kaynak/taşıma anahtarı.</summary>
    private const string OutboxKey = "payment";

    /// <summary>D-P5-7: başarısız outbox turundan sonra 1 sn bekle (modül davranışı korunur).</summary>
    private const int OutboxFailureBackoffSeconds = 1;

    public static IServiceCollection AddPayment(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<PaymentDbContext>((provider, options) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Payment")
                ?? throw new InvalidOperationException("ConnectionStrings:Payment tanımlı değil.");

            options.UseNpgsql(connectionString);
        });

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<PaymentService>();

        // P6-C1 (D-P6C-13): dış HTTP yüzeyi servis kimliği ister; audience izolasyonu politikada.
        // JWT doğrulaması host'ta tek kez kurulur (K2 konsolidasyonu).
        services.AddAuthorization(policies => policies.AddPolicy(
            AuthPolicies.Service,
            policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    AuthClaims.HasRole(context.User, AuthRoles.Service)
                    && AuthClaims.HasAudience(context.User, Audience))));

        // D-P5-7: Payment kendi outbox yayıncısını taşır; keyed (üç modül aynı host'ta).
        services.AddMetrics();
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddKeyedScoped<IOutboxSource, PaymentOutboxSource>(OutboxKey);
        services.AddKeyedSingleton<IOutboxTransport>(OutboxKey, (provider, _) =>
            new RabbitMqOutboxTransport(
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<RabbitMqOutboxTransport>>(),
                provider.GetRequiredService<IOptions<OutboxOptions>>()));
        services.AddSingleton<IHostedService>(provider =>
        {
            var shared = provider.GetRequiredService<IOptions<OutboxOptions>>().Value;

            // Host-genel anahtarlar aynı; yalnız Payment'ın hata geri çekilmesi farklı (D-P5-7).
            var options = new OutboxOptions
            {
                Enabled = shared.Enabled,
                PollIntervalSeconds = shared.PollIntervalSeconds,
                BatchSize = shared.BatchSize,
                FailureBackoffSeconds = OutboxFailureBackoffSeconds,
                ConnectionName = shared.ConnectionName,
            };

            return new OutboxDispatcher(
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredKeyedService<IOutboxTransport>(OutboxKey),
                Options.Create(options),
                new PaymentOutboxMetrics(
                    provider.GetRequiredService<IMeterFactory>(),
                    provider.GetRequiredService<IServiceScopeFactory>(),
                    provider.GetRequiredService<TimeProvider>(),
                    OutboxKey),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<OutboxDispatcher>>(),
                OutboxKey);
        });

        // D-P5-1: sağlayıcı modu host kurulurken (Map'te, ilk istekten önce) doğrulanır.
        services.AddSingleton<IPaymentProvider>(provider => PaymentProviderFactory.Create(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredService<IHostEnvironment>()));

        // K4: Booking → Payment süreç içi sözleşmesi.
        services.AddScoped<IPaymentService, PaymentServiceAdapter>();

        return services;
    }

    /// <summary>Host build'inden sonra: migration, sağlayıcı doğrulaması ve HTTP uçları.</summary>
    public static WebApplication MapPayment(this WebApplication app)
    {
        // Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
        if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.Migrate();
        }

        // Validation must run before the server starts; invalid mode fails startup, not the first request.
        app.Services.GetRequiredService<IPaymentProvider>();

        app.MapPaymentEndpoints();

        return app;
    }
}
