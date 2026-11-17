using Booking.Api.Booking.Ports;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// Booking HTTP yüzeyi test host'u: veritabanı geçici DB'ye yönlendirilir, ödeme Development fake.
/// K3: Booking, Availability'yi süreç içi <c>IAvailabilityService</c> ile çağırır → host'ta
/// <c>Booking + Availability</c> modülleri açılır; <c>/health/ready</c> kapısı doğrulanır.
/// Portlar (<see cref="ICatalogClient"/>, <see cref="IAvailabilityGateway"/>, <see cref="IPaymentGateway"/>)
/// <see cref="WithPorts"/> ile değiştirilir; AC-14/15 gerçek istemcileri geçirir.
/// </summary>
public sealed class BookingApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;

    public BookingApiFactory(string connectionString)
    {
        _connectionString = connectionString;

        // K3 modül kapısı: Booking + Availability (Booking süreç içi servisi kullanır).
        // Ayrı bir sonda factory'si kullanılır ve dispose edilir: bu factory'nin kendi host'u
        // başlamaz (WithPorts ile üretilen türev factory'lerde taban host sızmasın; metrik testleri
        // aynı "Kirala.Booking" meter'ını görmesin).
        using var probe = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(ConfigureWebHost);
        using var client = probe.CreateClient();
        ModuleGate.AssertLoaded(client, "Availability", "Booking");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // K3: Booking + Availability. UseSetting kullanılır çünkü ConfigureAppConfiguration
        // Program'ın Add aşamasından sonra uygulanır (modül seçimi orada okunur).
        builder.UseSetting("Modules:Enabled:0", "Booking");
        builder.UseSetting("Modules:Enabled:1", "Availability");

        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Booking"] = _connectionString,
                // K3: gerçek kullanım olmadıkça bağlantı kurulmaz; entegrasyon testleri kendi
                // Availability geçici veritabanını verir (WithPorts availabilityConnectionString).
                ["ConnectionStrings:Availability"] = _connectionString,
                ["Payments:Mode"] = "fake",
                // D-P3b-6: test host'larında arka plan işleri çalışmaz; testler RunOnceAsync çağırır.
                ["Outbox:Enabled"] = "false",
                ["Reaper:Enabled"] = "false",
                // P18: iade reaper'ı testlerde arka planda çalışmaz; RefundReaper.RunOnceAsync çağrılır.
                ["Refunds:Reaper:Enabled"] = "false",
                // Testlerde portlar değiştirilir; bu adresler yalnız yanlışlıkla gerçek çağrı olursa görünür.
                ["Catalog:BaseUrl"] = "http://catalog.invalid",
                // P6-A (D-P6-3): test issuer + test public anahtarı; gerçek RS256 yolu koşar.
                ["Auth:Issuer"] = TestTokens.Issuer,
                ["Auth:Audience"] = TestTokens.Audience,
                ["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem,
            }));
    }

    /// <summary>Host'u verilen port uygulamalarıyla kurar; <c>null</c> olan kayıt değişmez.</summary>
    public WebApplicationFactory<Program> WithPorts(
        ICatalogClient? catalog = null,
        IAvailabilityGateway? availability = null,
        IPaymentGateway? payment = null,
        TimeProvider? timeProvider = null,
        string? catalogBaseUrl = null,
        string? availabilityConnectionString = null)
        => WithWebHostBuilder(builder =>
        {
            if (catalogBaseUrl is not null || availabilityConnectionString is not null)
            {
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    var settings = new Dictionary<string, string?>();

                    if (catalogBaseUrl is not null)
                    {
                        settings["Catalog:BaseUrl"] = catalogBaseUrl;
                    }

                    if (availabilityConnectionString is not null)
                    {
                        settings["ConnectionStrings:Availability"] = availabilityConnectionString;
                    }

                    configuration.AddInMemoryCollection(settings);
                });
            }

            builder.ConfigureTestServices(services =>
            {
                if (catalog is not null)
                {
                    services.RemoveAll<ICatalogClient>();
                    services.AddSingleton(catalog);
                }

                if (availability is not null)
                {
                    services.RemoveAll<IAvailabilityGateway>();
                    services.AddSingleton(availability);
                }

                if (payment is not null)
                {
                    services.RemoveAll<IPaymentGateway>();
                    services.AddSingleton(payment);
                }

                if (timeProvider is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(timeProvider);
                }
            });
        });
}
