using System.Diagnostics.Metrics;
using Catalog.Api.Data;
using Catalog.Api.Items;
using Catalog.Api.Outbox;
using Kirala.Auth;
using Kirala.Messaging.Outbox;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Catalog.Api;

/// <summary>
/// K1: eski <c>Catalog.Api</c> sürecinin modül karşılığı. Host tek Kestrel'i çalıştırır;
/// bu sınıf yalnız DI kayıtları (<see cref="AddCatalog"/>) ve uç/migration (<see cref="MapCatalog"/>) verir.
/// Modüller birbirine derleme zamanında bağlanmaz; kompozisyon <c>Kirala.Host.Modules.ModuleRegistry</c>'de.
/// </summary>
public static class CatalogModule
{
    public const string Name = "Catalog";

    /// <summary>
    /// Satıcı yüzeyinin kabul ettiği audience (sözleşme sabiti). Host, JWT doğrulamasında kabul
    /// edilen audience'ları modüllerden toplar; izolasyon politika düzeyinde <c>HasAudience</c> ile sürer.
    /// </summary>
    public const string Audience = "kirala-api";

    /// <summary>K3: tek host'ta modül başına outbox publisher; keyed kaynak/taşıma anahtarı.</summary>
    private const string OutboxKey = "catalog";

    /// <summary>
    /// Bağlantı dizesi ilk istekte okunur; böylece testler host'u kendi veritabanına yönlendirebilir.
    /// </summary>
    public static IServiceCollection AddCatalog(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<CatalogDbContext>((provider, options) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Catalog")
                ?? throw new InvalidOperationException("ConnectionStrings:Catalog tanımlı değil.");

            options.UseNpgsql(connectionString);
        });

        services.AddSingleton(TimeProvider.System);

        // P20-A (D-P25-2): yalnız /api/vendor/* korunur; public GET'ler anonim kalır. Audience Booking
        // ve web BFF ile aynıdır (kirala-api); vendor rolü paylaşılan Kirala.Auth'tan gelir.
        // K2: JWT doğrulaması host'ta tek kez kurulur; burada yalnız politika tanımlanır. Host,
        // ValidAudiences'ı genişlettiği için audience assertion'ı politika düzeyinde ZORUNLUDUR.
        services.AddAuthorization(policies => policies.AddPolicy(
            AuthPolicies.Vendor,
            policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    AuthClaims.HasRole(context.User, AuthRoles.Vendor)
                    && AuthClaims.HasAudience(context.User, Audience))));

        // D-P4-1: paylaşılan yayıncı. Catalog kendi outbox'ını kendi EF sorgusuyla okur.
        // Outbox:Enabled=false iken arka plan döngüsü çalışmaz; test host'ları bunu kullanır.
        services.AddMetrics();
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));

        // K3: tek host'ta iki modülün outbox'ı da yayınlanır. Kaynak/taşıma keyed'dir; "son kayıt
        // kazanır" hatası (bir modülün outbox'ının hiç yayınlanmaması) imkânsız hale gelir.
        services.AddKeyedScoped<IOutboxSource, CatalogOutboxSource>(OutboxKey);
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
            new Kirala.Messaging.Outbox.OutboxMetrics(
                provider.GetRequiredService<IMeterFactory>(),
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<TimeProvider>(),
                "Kirala.Catalog",
                OutboxKey),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<OutboxDispatcher>>(),
            OutboxKey));

        // D-P4-3: seed ürün + item.upserted olaylarını aynı transaction'da yazar (CatalogSeed:Enabled).
        services.AddHostedService<CatalogSeederService>();

        return services;
    }

    /// <summary>
    /// Host build'inden sonra çağrılır: modüle özgü açılış işleri (migration) + uçlar.
    /// JWT doğrulaması ve auth ara katmanı host seviyesindedir (tek doğrulama).
    /// </summary>
    public static WebApplication MapCatalog(this WebApplication app)
    {
        // Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
        if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.Migrate();
        }

        app.MapItemsEndpoints();
        app.MapVendorItemsEndpoints();

        return app;
    }
}
