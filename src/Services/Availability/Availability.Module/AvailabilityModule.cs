using Availability.Api.Availability;
using Availability.Api.Data;
using Kirala.Auth;
using Kirala.Contracts.Availability;
using Microsoft.EntityFrameworkCore;

namespace Availability.Api;

/// <summary>
/// K3: eski <c>Availability.Api</c> sürecinin modül karşılığı. Host tek süreç/tek port çalıştırır.
/// <para>
/// K3: gRPC yüzeyi ve <c>:8081</c> kaldırıldı. Booking, <see cref="IAvailabilityService"/> (Contracts)
/// üzerinden süreç içi çağırır; modül yalnız DI + migration + servis implementasyonu sağlar.
/// Dış HTTP yüzeyi yoktur (sağlık host'a aittir).
/// </para>
/// </summary>
public static class AvailabilityModule
{
    public const string Name = "Availability";

    /// <summary>
    /// Modülün sözleşme audience'ı. K3'te dış gRPC yüzeyi kalmadığı için auth politikası yoktur;
    /// sabit, host'un <c>ValidAudiences</c> kümesinde (K2) geriye uyum için durur.
    /// </summary>
    public const string Audience = "availability-api";

    /// <summary>Bağlantı dizesi ilk istekte okunur; testler host'u kendi veritabanına yönlendirebilir.</summary>
    public static IServiceCollection AddAvailability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<AvailabilityDbContext>((provider, options) =>
        {
            var config = provider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString("Availability")
                ?? throw new InvalidOperationException("ConnectionStrings:Availability tanımlı değil.");

            options.UseNpgsql(connectionString);
        });

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<HoldService>();

        // K3: Booking ile süreç içi sözleşme. Çağrı başına scope (gRPC bağlantı semantiği) gateway'de kurulur.
        services.AddScoped<IAvailabilityService, AvailabilityServiceAdapter>();

        return services;
    }

    /// <summary>
    /// Host build'inden sonra: yalnız migration (K3'te dış uç yok). <c>/health</c> host'a aittir.
    /// </summary>
    public static WebApplication MapAvailability(this WebApplication app)
    {
        // Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
        if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>().Database.Migrate();
        }

        return app;
    }
}
