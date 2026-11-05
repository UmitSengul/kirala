using Booking.Api.Booking.Clients;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-13/14/15/16: Booking host'unu <c>Payments:Mode=real</c> + <c>Payment:BaseUrl</c> ile kurar.
/// Test, Payment TestServer'ına <c>PrimaryHttpMessageHandler</c> ile bağlanır; AC-14 için capture'a
/// simülasyon başlığı ekleyen bir <see cref="DelegatingHandler"/> verilebilir.
/// </summary>
public static class BookingApiFactoryPaymentExtensions
{
    public static WebApplicationFactory<Program> WithRealPayment(
        this WebApplicationFactory<Program> factory,
        string baseUrl,
        Func<HttpMessageHandler>? primaryHandler = null,
        Func<DelegatingHandler>? messageHandler = null)
        => factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Payments:Mode"] = "real",
                    ["Payment:BaseUrl"] = baseUrl,
                }));

            builder.ConfigureTestServices(services =>
            {
                var http = services.AddHttpClient(PaymentHttpClient.HttpClientName);

                if (primaryHandler is not null)
                {
                    http.ConfigurePrimaryHttpMessageHandler(primaryHandler);
                }

                if (messageHandler is not null)
                {
                    http.AddHttpMessageHandler(messageHandler);
                }
            });
        });
}
