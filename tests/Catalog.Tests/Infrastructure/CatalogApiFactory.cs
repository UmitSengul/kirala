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
/// P20-A (D-P25-9): Catalog artık auth ister; test host'u gerçek RS256 public anahtarını
/// <c>Auth:TestSigningKeyPem</c> ile verir (JWKS çağrısı yok, imza yolu gerçek).
/// </para>
/// </summary>
public sealed class CatalogApiFactory(
    string connectionString,
    TimeProvider? timeProvider = null,
    DbCommandInterceptor? interceptor = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Catalog"] = connectionString,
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
            if (timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(timeProvider);
            }

            // AC-3: outbox INSERT'ini patlatan interceptor'lı host (aynı veritabanı).
            if (interceptor is not null)
            {
                services.RemoveAll<DbContextOptions<CatalogDbContext>>();
                services.AddDbContext<CatalogDbContext>((provider, options) =>
                {
                    var connection = provider.GetRequiredService<IConfiguration>()
                        .GetConnectionString("Catalog")
                        ?? throw new InvalidOperationException("ConnectionStrings:Catalog tanımlı değil.");

                    options.UseNpgsql(connection);
                    options.AddInterceptors(interceptor);
                });
            }
        });
    }
}
