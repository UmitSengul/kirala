using Booking.Api.Booking.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Booking.Api.Booking.Payments;

/// <summary>
/// K4 ödeme modu: <c>unavailable</c> varsayılan; <c>fake</c> yalnız Development;
/// <c>inprocess</c> (<c>IPaymentService</c>, süreç içi) varsayılan üretim yolu.
/// <c>real</c> (HTTP) K4'te kaldırıldı. Mod doğrulaması host kurulurken (Map, ilk istekten önce) yapılır.
/// </summary>
public static class PaymentGatewayFactory
{
    public const string UnavailableMode = "unavailable";
    public const string FakeMode = "fake";
    public const string InProcessMode = "inprocess";

    public static string ResolveMode(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = (configuration["Payments:Mode"] ?? InProcessMode).Trim().ToLowerInvariant();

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

            case InProcessMode:
                return mode;

            default:
                throw new InvalidOperationException(
                    $"Bilinmeyen Payments:Mode: '{mode}'. Geçerli değerler: inprocess, unavailable, fake.");
        }
    }

    /// <summary>Gerçek mod dışındaki portlar; <c>inprocess</c> Program'da gateway olarak kaydedilir.</summary>
    public static IPaymentGateway Create(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = ResolveMode(configuration, environment);

        return mode switch
        {
            UnavailableMode => new UnavailablePaymentGateway(),
            FakeMode => new FakePaymentGateway(configuration.GetValue("PaymentFake:Decline", false)),
            InProcessMode => throw new InvalidOperationException(
                "Payments:Mode=inprocess gateway'i BookingModule tarafından kaydedilir."),
            _ => throw new InvalidOperationException($"Bilinmeyen Payments:Mode: '{mode}'."),
        };
    }
}
