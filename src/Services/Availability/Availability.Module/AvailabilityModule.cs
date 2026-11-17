using Availability.Api.Availability;
using Availability.Api.Data;
using Availability.Api.Grpc;
using Kirala.Auth;
using Microsoft.EntityFrameworkCore;

namespace Availability.Api;

/// <summary>
/// K2: eski <c>Availability.Api</c> sürecinin modül karşılığı. Host tek süreç/tek port çalıştırır;
/// DI kayıtları <see cref="AddAvailability"/>, gRPC yüzeyi <see cref="MapAvailability"/>.
/// <para>
/// K2 sınırı: taşıma hâlâ gRPC'dir (host içi, 8081 h2c). Booking süreç içi
/// <c>IAvailabilityService</c>'e geçiş K3'te; o zaman 8081 kalkar.
/// </para>
/// </summary>
public static class AvailabilityModule
{
    public const string Name = "Availability";

    /// <summary>
    /// gRPC yüzeyinin kabul ettiği audience (sözleşme sabiti; eski <c>Auth:Audience</c> okumasının yerini alır).
    /// Host, JWT doğrulamasında kabul edilen audience'ları modüllerden toplar.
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

        // P6-C2 (D-P6C-13): gRPC yüzeyi servis kimliği ister; audience izolasyonu politika düzeyinde.
        // JWT doğrulaması host'ta tek kez kurulur (AddKiralaAuth); burada yalnız politika tanımlanır.
        services.AddAuthorization(policies => policies.AddPolicy(
            AuthPolicies.Service,
            policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context =>
                    AuthClaims.HasRole(context.User, AuthRoles.Service)
                    && AuthClaims.HasAudience(context.User, Audience))));

        // AC-10: deadline kontrolü yalnız bu servisin çağrılarına uygulanır.
        services.AddSingleton<DeadlineInterceptor>();
        services.AddGrpc().AddServiceOptions<AvailabilityGrpcService>(options =>
            options.Interceptors.Add<DeadlineInterceptor>());

        return services;
    }

    /// <summary>
    /// Host build'inden sonra: migration + gRPC yüzeyi. <c>/health</c> host'a aittir (tek uç).
    /// K2/K3: endpoint'ler host'un 8081 h2c dinleyicisinde (loopback) sunulur.
    /// </summary>
    public static WebApplication MapAvailability(this WebApplication app)
    {
        // Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
        if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>().Database.Migrate();
        }

        app.MapGrpcService<AvailabilityGrpcService>().RequireAuthorization(AuthPolicies.Service);

        return app;
    }
}
