using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payment.Api.Providers;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// K4: Booking host'unu <c>Payments:Mode=inprocess</c> + Payment modülü + geçici Payment DB'si ile
/// kurar. Sağlayıcı simülasyonu artık HTTP başlığı değil DI'dır: testler <see cref="IPaymentProvider"/>
/// yerine kendi çiftini verir (capture timeout, decline vb.).
/// </summary>
public static class BookingApiFactoryPaymentExtensions
{
    public const string PaymentInProcessMode = "inprocess";

    public static WebApplicationFactory<Program> WithInProcessPayment(
        this WebApplicationFactory<Program> factory,
        string paymentConnectionString,
        IPaymentProvider? provider = null)
        => factory.WithWebHostBuilder(builder =>
        {
            // Modül seçimi Program'ın Add aşamasında okunur → UseSetting (ConfigureAppConfiguration geç kalır).
            builder.UseSetting("Modules:Enabled:2", "Payment");

            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Payments:Mode"] = PaymentInProcessMode,
                    ["ConnectionStrings:Payment"] = paymentConnectionString,
                    // Sağlayıcı modu: simüle sağlayıcı yalnız Development'ta; testler kendi çiftini verebilir.
                    ["Payment:Provider:Mode"] = PaymentProviderFactory.SimulatedMode,
                }));

            if (provider is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IPaymentProvider>();
                    services.AddSingleton(provider);
                });
            }
        });
}
