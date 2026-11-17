using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Availability.Tests.Infrastructure;

/// <summary>
/// API host'unu test veritabanına yönlendirir; gRPC çağrıları TestServer üzerinden gerçek kanalla
/// yapılır. K2: entry point <c>Kirala.Host</c>'tur ve yalnız Availability modülü açılır; açılışta
/// <c>/health/ready</c> ile modül kapısı doğrulanır.
/// <para>
/// P6-C2: issuer/audience her ortamda verilir; test imza anahtarı <b>yalnız</b>
/// Development/Testing'de eklenir (üretimde <c>AuthOptions.Read</c> host'u durdurur).
/// <c>Auth:Audience</c> bilinçli olarak override edilmez: host appsettings'teki <c>kirala-api</c>
/// (web BFF) kabul listesinde kalmalı ki AC-31 yanlış-audience token'ı 401 değil 403 alsın.
/// </para>
/// </summary>
public sealed class AvailabilityApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public AvailabilityApiFactory(string connectionString)
    {
        _connectionString = connectionString;

        // K2 modül kapısı: Availability testleri Catalog/Search modüllerini açmamalı.
        using var client = CreateClient();
        ModuleGate.AssertLoaded(client, "Availability");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // K2: yalnız Availability modülü. UseSetting kullanılır çünkü ConfigureAppConfiguration
        // Program'ın Add aşamasından sonra uygulanır (modül seçimi orada okunur).
        builder.UseSetting("Modules:Enabled:0", "Availability");

        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Availability"] = _connectionString,
                ["Auth:Issuer"] = TestServiceTokens.Issuer,
                ["Auth:TestSigningKeyPem"] = TestServiceTokens.PublicKeyPem,
            }));
    }
}
