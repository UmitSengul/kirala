using System.Net;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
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
    public void D_P3_3_real_modu_startup_hatasi()
    {
        using var factory = CreateFactory("real", "Production");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("real", exception.ToString(), StringComparison.OrdinalIgnoreCase);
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
                }));
        });

        using var scope = factory.Services.CreateScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGateway>();

        Assert.IsType<UnavailablePaymentGateway>(gateway);
    }

    private static WebApplicationFactory<Program> CreateFactory(string mode, string environment)
        => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Payments:Mode"] = mode,
                    ["ConnectionStrings:Booking"] = ConnectionString,
                    // D-P3b-6: test host'unda outbox arka plan işi kapalı.
                    ["Outbox:Enabled"] = "false",
                }));
        });
}
