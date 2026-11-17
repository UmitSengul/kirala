using Booking.Api.Booking.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Booking.Api.Booking.Payments;

/// <summary>
/// D-P5-8 ödeme modu: <c>unavailable</c> varsayılan; <c>fake</c> yalnız Development;
/// <c>real</c> Payment HTTP istemcisini seçer ve <c>Payment:BaseUrl</c> ister.
/// Mod doğrulaması host kurulurken (Build sonrası, ilk istekten önce) yapılır (Program).
/// </summary>
public static class PaymentGatewayFactory
{
    public const string UnavailableMode = "unavailable";
    public const string FakeMode = "fake";
    public const string RealMode = "real";

    public static string ResolveMode(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = (configuration["Payments:Mode"] ?? UnavailableMode).Trim().ToLowerInvariant();

        switch (mode)
        {
            case UnavailableMode:
                return mode;

            case FakeMode:
                if (!environment.IsDevelopment())
                {
                    throw new InvalidOperationException(
                        "Payments:Mode=fake yalnız Development ortamında kullanılabilir.");
                }

                return mode;

            case RealMode:
                if (string.IsNullOrWhiteSpace(configuration["Payment:BaseUrl"]))
                {
                    throw new InvalidOperationException(
                        "Payments:Mode=real için Payment:BaseUrl tanımlı olmalı.");
                }

                return mode;

            default:
                throw new InvalidOperationException(
                    $"Bilinmeyen Payments:Mode: '{mode}'. Geçerli değerler: unavailable, fake, real.");
        }
    }

    /// <summary>Gerçek mod dışındaki portlar; <c>real</c> Program'da HTTP istemcisiyle kaydedilir.</summary>
    public static IPaymentGateway Create(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = ResolveMode(configuration, environment);

        return mode switch
        {
            UnavailableMode => new UnavailablePaymentGateway(),
            FakeMode => new FakePaymentGateway(configuration.GetValue("PaymentFake:Decline", false)),
            _ => throw new InvalidOperationException(
                "Payments:Mode=real HTTP istemcisi Program tarafından kaydedilir."),
        };
    }
}
