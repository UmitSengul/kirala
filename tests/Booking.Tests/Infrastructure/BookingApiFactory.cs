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
/// Portlar (<see cref="ICatalogClient"/>, <see cref="IAvailabilityGateway"/>, <see cref="IPaymentGateway"/>)
/// <see cref="WithPorts"/> ile değiştirilir; AC-14/15 gerçek istemcileri geçirir.
/// </summary>
public sealed class BookingApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Booking"] = connectionString,
                ["Payments:Mode"] = "fake",
                // D-P3b-6: test host'larında arka plan işleri çalışmaz; testler RunOnceAsync çağırır.
                ["Outbox:Enabled"] = "false",
                ["Reaper:Enabled"] = "false",
                // P18: iade reaper'ı testlerde arka planda çalışmaz; RefundReaper.RunOnceAsync çağrılır.
                ["Refunds:Reaper:Enabled"] = "false",
                // Testlerde portlar değiştirilir; bu adresler yalnız yanlışlıkla gerçek çağrı olursa görünür.
                ["Catalog:BaseUrl"] = "http://catalog.invalid",
                // P8-A: üretim kanalı TLS ister (secure credentials http şemasıyla kurulamaz); testler
                // gerçek gateway'i kullanmaz, portlar fake ile değiştirilir. Gerçek TLS yolu canlı smoke'ta.
                ["Availability:GrpcAddress"] = "https://availability.invalid",
                ["Availability:Grpc:CaPath"] = "/certs/ca.crt",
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
        string? catalogBaseUrl = null)
        => WithWebHostBuilder(builder =>
        {
            if (catalogBaseUrl is not null)
            {
                builder.ConfigureAppConfiguration((_, configuration) =>
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Catalog:BaseUrl"] = catalogBaseUrl,
                    }));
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
