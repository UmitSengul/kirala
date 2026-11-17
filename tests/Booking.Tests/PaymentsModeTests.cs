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
    public void K4_inprocess_modu_payment_modulu_olmadan_startup_hatasi()
    {
        // K4: inprocess gateway süreç içi IPaymentService ister; modül kapalıysa host açılmaz.
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Modules:Enabled:0", "Booking");
            builder.UseSetting("Modules:Enabled:1", "Availability");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["Payments:Mode"] = "inprocess",
                    ["ConnectionStrings:Booking"] = ConnectionString,
                    ["ConnectionStrings:Availability"] = ConnectionString,
                    ["Outbox:Enabled"] = "false",
                    ["Reaper:Enabled"] = "false",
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

        Assert.Contains("IPaymentService", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void K4_inprocess_modu_surec_ici_gateway_kurar()
    {
        using var factory = CreateFactory("inprocess", "Development");
        using var client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();

        Assert.IsType<InProcessPaymentGateway>(gateway);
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
    public void K4_varsayilan_inprocess()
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
                    // K4: varsayılan mod inprocess; Payment modülü host'ta (CS en azından çözülebilir olmalı).
                    ["ConnectionStrings:Payment"] = ConnectionString,
                    ["Reaper:Enabled"] = "false",
                    // P6-A: auth startup doğrulaması için issuer/audience; Production'da test anahtarı yok.
                    ["Auth:Issuer"] = TestTokens.Issuer,
                    ["Auth:Audience"] = TestTokens.Audience,
                }));
        });

        using var scope = factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();

        Assert.IsType<InProcessPaymentGateway>(gateway);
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
                    // K4: inprocess Map fail-fast'i Payment DbContext'ini çözebilmeli (bağlantı kurulmaz).
                    ["ConnectionStrings:Payment"] = ConnectionString,
                    ["ConnectionStrings:Availability"] = ConnectionString,
                    ["Reaper:Enabled"] = "false",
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
