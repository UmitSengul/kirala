using Booking.Api.Booking.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Booking.Api.Booking.Payments;

/// <summary>
/// D-P3-3 ödeme modu: <c>unavailable</c> varsayılan; <c>fake</c> yalnız Development;
/// <c>real</c> P4'e kadar startup hatası. Mod doğrulaması host kurulurken yapılır (Program).
/// </summary>
public static class PaymentGatewayFactory
{
    public static IPaymentGateway Create(IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = (configuration["Payments:Mode"] ?? "unavailable").Trim().ToLowerInvariant();

        return mode switch
        {
            "unavailable" => new UnavailablePaymentGateway(),
            "fake" => environment.IsDevelopment()
                ? new FakePaymentGateway(configuration.GetValue("PaymentFake:Decline", false))
                : throw new InvalidOperationException(
                    "Payments:Mode=fake yalnız Development ortamında kullanılabilir."),
            "real" => throw new InvalidOperationException("Payments:Mode=real henüz uygulanmadı (P4)."),
            _ => throw new InvalidOperationException(
                $"Bilinmeyen Payments:Mode: '{mode}'. Geçerli değerler: unavailable, fake, real."),
        };
    }
}
