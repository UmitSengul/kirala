using Booking.Api.Auth.Client;
using Booking.Api.Booking.Clients;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-13/14/15/16 + P6-C1: Booking host'unu <c>Payments:Mode=real</c> + <c>Payment:BaseUrl</c> ile kurar.
/// Test, Payment TestServer'ına <c>PrimaryHttpMessageHandler</c> ile bağlanır; AC-14 için capture'a
/// simülasyon başlığı ekleyen bir <see cref="DelegatingHandler"/> verilebilir.
/// <para>
/// D-P6C-6: gerçek modda servis istemcisi ayarları zorunludur; testte token sağlayıcısı
/// stub'lanır (aksi halde testler Keycloak'a çıkar). Varsayılan stub, Payment TestServer'ının
/// kabul ettiği test imzalı servis token'ını üretir; AC-24/26 kendi sağlayıcısını geçirir.
/// </para>
/// </summary>
public static class BookingApiFactoryPaymentExtensions
{
    public const string PaymentAudience = "payment-api";

    public static WebApplicationFactory<Program> WithRealPayment(
        this WebApplicationFactory<Program> factory,
        string baseUrl,
        Func<HttpMessageHandler>? primaryHandler = null,
        Func<DelegatingHandler>? messageHandler = null,
        IServiceTokenProvider? tokenProvider = null)
        => factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Payments:Mode"] = "real",
                    ["Payment:BaseUrl"] = baseUrl,
                    // D-P6C-4: real mod startup doğrulaması; gerçek sağlayıcı stub'landığı için
                    // token adresi testte çağrılmaz (secret test değeridir).
                    ["Auth:ServiceClients:Payment:ClientId"] = "booking-payment",
                    ["Auth:ServiceClients:Payment:ClientSecret"] = "test-service-secret",
                    ["Auth:ServiceClients:Payment:TokenUrl"] =
                        "http://keycloak.invalid/realms/kirala/protocol/openid-connect/token",
                }));

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IServiceTokenProvider>();
                services.AddSingleton(tokenProvider ?? new TestPaymentServiceTokenProvider());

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

    /// <summary>
    /// AC-24/26: sabit token döndüren stub (gerçek token kaynağı yerine yalnız testte).
    /// </summary>
    public sealed class FixedServiceTokenProvider(string token) : IServiceTokenProvider
    {
        public Task<string> GetTokenAsync(string clientName, CancellationToken cancellationToken = default)
            => Task.FromResult(token);
    }

    /// <summary>
    /// Varsayılan stub: Payment TestServer'ının (test imza anahtarı) kabul ettiği, her çağrıda
    /// taze üretilen <c>aud=payment-api</c>, <c>role=service</c> token'ı. Keycloak'a çıkılmaz.
    /// </summary>
    public sealed class TestPaymentServiceTokenProvider : IServiceTokenProvider
    {
        public Task<string> GetTokenAsync(string clientName, CancellationToken cancellationToken = default)
            => Task.FromResult(TestTokens.CreateWithAudience(
                PaymentAudience,
                "booking-payment",
                "service"));
    }
}
