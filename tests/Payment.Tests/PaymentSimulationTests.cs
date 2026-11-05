using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payment.Api.Providers;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-11 + D-P5-1: simülasyon başlığı yalnız Development; mod doğrulaması startup'ta.</summary>
[Collection("payment-db")]
public class PaymentSimulationTests(PaymentFixture fixture)
{
    [Fact]
    public async Task AC_11_simulasyon_yalniz_dev()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var okKey = Guid.NewGuid();
        var ok = await AuthorizeAsync(client, okKey, simulation: "ok");
        Assert.Equal(HttpStatusCode.Created, ok.Status);
        Assert.Equal("Authorized", PaymentHttp.Status(ok.Body));

        var declinedKey = Guid.NewGuid();
        var decline = await AuthorizeAsync(client, declinedKey, simulation: "decline");
        Assert.Equal(HttpStatusCode.PaymentRequired, decline.Status);
        Assert.Equal("payment.declined", PaymentHttp.Code(decline.Body));

        var timeoutKey = Guid.NewGuid();
        var timeout = await AuthorizeAsync(client, timeoutKey, simulation: "timeout");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, timeout.Status);
        Assert.Equal("payment.unavailable", PaymentHttp.Code(timeout.Body));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(1, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == okKey));
        Assert.Equal(1, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == declinedKey));
        // Zaman aşımında kayıt bırakılmaz; yeniden denenebilir.
        Assert.Equal(0, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == timeoutKey));

        var badHeader = await AuthorizeAsync(client, Guid.NewGuid(), simulation: "bogus");
        Assert.Equal(HttpStatusCode.BadRequest, badHeader.Status);
        Assert.Equal("request.invalid", PaymentHttp.Code(badHeader.Body));
    }

    [Fact]
    public async Task AC_11_production_simulasyon_basligi_reddedilir()
    {
        using var factory = fixture.CreateFactory(environment: "Production", mode: "unavailable");
        using var client = factory.CreateClient();

        var key = Guid.NewGuid();
        var response = await AuthorizeAsync(client, key, simulation: "decline");

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("simulation.not_allowed", PaymentHttp.Code(response.Body));

        await using var db = fixture.CreateDbContext();
        Assert.Equal(0, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == key));

        // Başlık yokken mod unavailable: 503, kayıt yok.
        var unavailableKey = Guid.NewGuid();
        var unavailable = await AuthorizeAsync(client, unavailableKey);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.Status);
        Assert.Equal("payment.unavailable", PaymentHttp.Code(unavailable.Body));
        Assert.Equal(0, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == unavailableKey));
    }

    [Fact]
    public void D_P5_1_simulated_production_startup_hatasi()
    {
        using var factory = fixture.CreateFactory(environment: "Production", mode: "simulated");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("simulated", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D_P5_1_real_modu_startup_hatasi()
    {
        using var factory = fixture.CreateFactory(environment: "Production", mode: "real");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("real", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D_P5_1_bilinmeyen_mod_startup_hatasi()
    {
        using var factory = fixture.CreateFactory(environment: "Production", mode: "bogus");

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("bogus", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D_P5_1_development_simulated_host_kurulur()
    {
        using var factory = fixture.CreateFactory(environment: "Development", mode: "simulated");

        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredService<IPaymentProvider>();

        Assert.IsType<SimulatedPaymentProvider>(provider);
    }

    private static Task<(HttpStatusCode Status, System.Text.Json.JsonElement Body)> AuthorizeAsync(
        HttpClient client,
        Guid key,
        string? simulation = null)
        => PaymentHttp.AuthorizeAsync(
            client,
            key.ToString("D"),
            new
            {
                bookingId = Guid.NewGuid(),
                customerId = Guid.NewGuid(),
                amount = 45.00m,
                currency = "EUR",
            },
            simulation);
}
