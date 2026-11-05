using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payment.Api.Providers;

namespace Payment.Tests.Infrastructure;

/// <summary>
/// Payment HTTP yüzeyi test host'u: veritabanı geçici DB'ye, ortam/mod açıkça verilir.
/// Sağlayıcı sayacı gereken testler <c>provider</c> ile gerçek portu değiştirir.
/// </summary>
public sealed class PaymentApiFactory(
    string connectionString,
    string environment = "Development",
    string mode = "simulated",
    IPaymentProvider? provider = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Payment"] = connectionString,
                ["Payment:Provider:Mode"] = mode,
                // Test host'larında arka plan işleri çalışmaz; testler RunOnceAsync çağırır.
                ["Outbox:Enabled"] = "false",
            }));

        if (provider is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPaymentProvider>();
                services.AddSingleton(provider);
            });
        }
    }
}
