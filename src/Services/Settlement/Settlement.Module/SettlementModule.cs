using Kirala.Auth;
using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Settlement.Api.Configuration;
using Settlement.Api.Data;
using Settlement.Api.Endpoints;
using Settlement.Api.Events;
using Settlement.Api.Ledger;
using Settlement.Api.Metrics;
using Settlement.Api.Payouts;

namespace Settlement.Api;

/// <summary>
/// K4: eski <c>Settlement.Api</c> sürecinin modül karşılığı. HTTP uçları (admin/vendor) ve
/// <c>booking.confirmed</c>/<c>payment.refunded</c> tüketicisi aynı host'ta çalışır.
/// <para>
/// K4: Search ile birlikte iki tüketici olduğu için handler/observer/options ve
/// <see cref="RabbitMqConsumerHost"/> **keyed** kaydedilir; "son kayıt kazanır" ile bir tüketicinin
/// diğerinin observer'ına yazması imkânsızdır.
/// </para>
/// </summary>
public static class SettlementModule
{
    public const string Name = "Settlement";

    /// <summary>Settlement HTTP yüzeyinin audience'ı (web BFF ile aynı; sözleşme sabiti).</summary>
    public const string Audience = "kirala-api";

    /// <summary>K4: iki tüketici (Search + Settlement) aynı host'ta; keyed anahtar.</summary>
    private const string ConsumerKey = "settlement";

    public static IServiceCollection AddSettlement(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<SettlementDbContext>((provider, options) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Settlement")
                ?? throw new InvalidOperationException("ConnectionStrings:Settlement tanımlı değil.");

            options.UseNpgsql(connectionString);
        });

        services.AddSingleton(TimeProvider.System);
        services.Configure<SettlementOptions>(
            configuration.GetSection(SettlementOptions.SectionName));

        // AC-9: sayaçlar + DLQ gözlemcisi (paylaşılan host metrik isimlerini bilmez).
        services.AddMetrics();
        services.AddSingleton<SettlementMetrics>();

        // D-P26-6/7: her mesaj kendi DI scope'unda işlenir; DbContext scoped kalır.
        services.AddScoped<SaleLedger>();
        services.AddScoped<RefundLedger>();
        services.AddScoped<SettlementQueries>();
        services.AddScoped<PayoutService>();
        services.AddScoped<BookingConfirmedHandler>();
        services.AddScoped<PaymentRefundedHandler>();
        services.AddScoped<SettlementEventDispatcher>();

        // D-P26-7: tek kuyruk iki routing anahtarına bağlanır; keyed (Search tüketicisiyle çakışmaz).
        services.AddKeyedSingleton<IConsumerHandler, ScopedSettlementConsumer>(ConsumerKey);
        services.AddKeyedSingleton<IConsumerObserver>(ConsumerKey, (provider, _) =>
            provider.GetRequiredService<SettlementMetrics>());
        services.AddKeyedSingleton(ConsumerKey, (provider, _) =>
        {
            var options = provider.GetRequiredService<IOptions<SettlementOptions>>().Value;

            return new RabbitMqConsumerOptions
            {
                Enabled = options.ConsumerEnabled,
                ExchangeName = options.ExchangeName,
                QueueName = options.QueueName,
                RoutingKeys = options.RoutingKeys,
                DeadLetterQueueName = options.DeadLetterQueueName,
                Prefetch = options.Prefetch,
                MaxAttempts = options.MaxAttempts,
                RetryDelayMilliseconds = options.RetryDelayMilliseconds,
                ConnectionName = "settlement-consumer",
            };
        });
        services.AddSingleton<IHostedService>(provider => new RabbitMqConsumerHost(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredKeyedService<RabbitMqConsumerOptions>(ConsumerKey),
            provider.GetRequiredKeyedService<IConsumerHandler>(ConsumerKey),
            provider.GetRequiredKeyedService<IConsumerObserver>(ConsumerKey),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<RabbitMqConsumerHost>>()));

        // D-P26-8: admin + vendor politikaları; audience izolasyonu politika düzeyinde (K2 deseni).
        services.AddAuthorization(policies =>
        {
            policies.AddPolicy(
                AuthPolicies.Admin,
                policy => policy
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context =>
                        AuthClaims.HasRole(context.User, AuthRoles.Admin)
                        && AuthClaims.HasAudience(context.User, Audience)));

            policies.AddPolicy(
                AuthPolicies.Vendor,
                policy => policy
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context =>
                        AuthClaims.HasRole(context.User, AuthRoles.Vendor)
                        && AuthClaims.HasAudience(context.User, Audience)));
        });

        return services;
    }

    /// <summary>
    /// Host build'inden sonra: migration, komisyon oranı doğrulaması ve HTTP uçları.
    /// Tüketici hosted service olarak <c>Run</c> ile başlar.
    /// </summary>
    public static WebApplication MapSettlement(this WebApplication app)
    {
        // Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
        if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<SettlementDbContext>().Database.Migrate();
        }

        // AC-2: geçersiz komisyon oranı (0 ≤ r < 1 dışı) host'u durdurur; ilk istekte değil.
        app.Services.GetRequiredService<IOptions<SettlementOptions>>().Value.Validate();

        app.MapSettlementEndpoints();

        return app;
    }
}
