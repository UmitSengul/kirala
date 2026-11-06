using System.Net;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Tests;

/// <summary>D-P3-3: ödeme modu doğrulaması; <c>fake</c> yalnız Development'ta.</summary>
public sealed class PaymentsModeTests
{
    private const string ConnectionString =
        "Host=localhost;Port=5432;Database=booking;Username=booking;Password=booking_dev";

    [Fact]
    public void D_P3_3_fake_production_startup_hatasi()
    {
        using var factory = CreateFactory("fake", "Production");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("fake", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D_P5_8_real_modu_baseurl_olmadan_startup_hatasi()
    {
        // P5-B: real mod artık uygulandı; hata yalnız eksik Payment:BaseUrl'den gelir.
        using var factory = CreateFactory("real", "Development");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Payment:BaseUrl", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void D_P5_8_real_modu_development_host_kurulur()
    {
        using var factory = CreateFactory(
            "real",
            "Development",
            new Dictionary<string, string?> { ["Payment:BaseUrl"] = "http://payment" });
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();

        Assert.IsType<PaymentHttpClient>(gateway);
    }

    [Fact]
    public void D_P3_3_bilinmeyen_mod_startup_hatasi()
    {
        using var factory = CreateFactory("bogus", "Production");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("bogus", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task D_P3_3_fake_development_host_kurulur()
    {
        using var factory = CreateFactory("fake", "Development");
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();

        Assert.IsType<FakePaymentGateway>(gateway);
    }

    [Fact]
    public void D_P3_3_varsayilan_unavailable()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Booking"] = ConnectionString,
                    // D-P3b-6: test host'unda outbox arka plan işi kapalı.
                    ["Outbox:Enabled"] = "false",
                    // P18: iade reaper'ı test host'unda arka planda çalışmaz.
                    ["Refunds:Reaper:Enabled"] = "false",
                    // P6-A: auth startup doğrulaması için issuer/audience; Production'da test anahtarı yok.
                    ["Auth:Issuer"] = TestTokens.Issuer,
                    ["Auth:Audience"] = TestTokens.Audience,
                }));
        });

        using var scope = factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();

        Assert.IsType<UnavailablePaymentGateway>(gateway);
    }

    [Fact]
    public void P6_A_production_test_anahtari_startup_hatasi()
    {
        // D-P6-3: test imza anahtarı üretimde host'u durdurur (anahtar sızmasın).
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Booking"] = ConnectionString,
                    ["Outbox:Enabled"] = "false",
                    // P18: iade reaper'ı test host'unda arka planda çalışmaz.
                    ["Refunds:Reaper:Enabled"] = "false",
                };

                foreach (var (key, value) in TestAuth.Configuration())
                {
                    settings[key] = value;
                }

                configuration.AddInMemoryCollection(settings);
            });
        });

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("TestSigningKeyPem", exception.ToString(), StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string mode,
        string environment,
        IReadOnlyDictionary<string, string?>? extra = null)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["Payments:Mode"] = mode,
                    ["ConnectionStrings:Booking"] = ConnectionString,
                    // D-P3b-6: test host'unda outbox arka plan işi kapalı.
                    ["Outbox:Enabled"] = "false",
                    // P18: iade reaper'ı test host'unda arka planda çalışmaz.
                    ["Refunds:Reaper:Enabled"] = "false",
                };

                foreach (var (key, value) in TestAuth.Configuration(
                    withTestSigningKey: environment == "Development"))
                {
                    settings[key] = value;
                }

                if (extra is not null)
                {
                    foreach (var (key, value) in extra)
                    {
                        settings[key] = value;
                    }
                }

                configuration.AddInMemoryCollection(settings);
            });
        });
}
