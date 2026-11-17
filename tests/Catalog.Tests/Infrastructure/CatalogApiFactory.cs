using Catalog.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Catalog.Tests.Infrastructure;

/// <summary>
/// API host'unu test veritabanına yönlendirir. Arka plan yayıncısı ve seed kapalıdır:
/// outbox testleri kendi dispatcher'larını/seed'lerini doğrudan çalıştırır (D-P4-1).
/// <para>
/// K1: entry point <c>Kirala.Host</c>'tur; bu factory yalnız <c>Catalog</c> modülünü açar
/// (<c>Modules:Enabled</c>). Açılışta <c>/health/ready</c> ile kapı doğrulanır.
/// </para>
/// <para>
/// P20-A (D-P25-9): Catalog artık auth ister; test host'u gerçek RS256 public anahtarını
/// <c>Auth:TestSigningKeyPem</c> ile verir (JWKS çağrısı yok, imza yolu gerçek).
/// </para>
/// </summary>
public sealed class CatalogApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly TimeProvider? _timeProvider;
    private readonly DbCommandInterceptor? _interceptor;

    public CatalogApiFactory(
        string connectionString,
        TimeProvider? timeProvider = null,
        DbCommandInterceptor? interceptor = null)
    {
        _connectionString = connectionString;
        _timeProvider = timeProvider;
        _interceptor = interceptor;

        // K1 modül kapısı: Catalog testleri Search modülünü açmamalı.
        using var client = CreateClient();
        ModuleGate.AssertLoaded(client, "Catalog");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // K1: yalnız Catalog modülü. UseSetting kullanılır çünkü ConfigureAppConfiguration
        // Program'ın Add aşamasından sonra uygulanır (modül seçimi orada okunur).
        builder.UseSetting("Modules:Enabled:0", "Catalog");

        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Catalog"] = _connectionString,
                ["Outbox:Enabled"] = "false",
                ["CatalogSeed:Enabled"] = "false",
                ["Auth:Issuer"] = TestTokens.Issuer,
                ["Auth:Issuers:0"] = TestTokens.Issuer,
                ["Auth:Audience"] = TestTokens.Audience,
                ["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem,
            }));

        builder.ConfigureTestServices(services =>
        {
            // AC-6/AC-7: updatedAt/deletedAt deterministik olsun diye sahte saat.
            if (_timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(_timeProvider);
            }

            // AC-3: outbox INSERT'ini patlatan interceptor'lı host (aynı veritabanı).
            if (_interceptor is not null)
            {
                services.RemoveAll<DbContextOptions<CatalogDbContext>>();
                services.AddDbContext<CatalogDbContext>((provider, options) =>
                {
                    var connection = provider.GetRequiredService<IConfiguration>()
                        .GetConnectionString("Catalog")
                        ?? throw new InvalidOperationException("ConnectionStrings:Catalog tanımlı değil.");

                    options.UseNpgsql(connection);
                    options.AddInterceptors(_interceptor);
                });
            }
        });
    }
}
