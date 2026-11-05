using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Catalog.Tests.Infrastructure;

/// <summary>
/// API host'unu test veritabanına yönlendirir. Arka plan yayıncısı ve seed kapalıdır:
/// outbox testleri kendi dispatcher'larını/seed'lerini doğrudan çalıştırır (D-P4-1).
/// </summary>
public sealed class CatalogApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Catalog"] = connectionString,
                ["Outbox:Enabled"] = "false",
                ["CatalogSeed:Enabled"] = "false",
            }));
    }
}
