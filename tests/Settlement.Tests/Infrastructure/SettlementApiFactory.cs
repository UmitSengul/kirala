using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Settlement.Tests.Infrastructure;

/// <summary>
/// API/tüketici host'unu test veritabanına yönlendirir. Varsayılan olarak tüketici kapalıdır:
/// API testleri broker'a bağlanmaz; consumer testleri ayarları ezerek açar (D-P26-10).
/// </summary>
public sealed class SettlementApiFactory(
    string connectionString,
    TimeProvider? timeProvider = null,
    IReadOnlyDictionary<string, string?>? settings = null,
    string environmentName = "Development",
    ILoggerProvider? loggerProvider = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environmentName);

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["ConnectionStrings:Settlement"] = connectionString,
                ["Settlement:ConsumerEnabled"] = "false",
                ["Settlement:MaxAttempts"] = "3",
                ["Settlement:RetryDelayMilliseconds"] = "10",
                ["Auth:Issuer"] = TestTokens.Issuer,
                ["Auth:Issuers:0"] = TestTokens.Issuer,
                ["Auth:Audience"] = TestTokens.Audience,
                ["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem,
            };

            if (settings is not null)
            {
                foreach (var (key, value) in settings)
                {
                    values[key] = value;
                }
            }

            configuration.AddInMemoryCollection(values);
        });

        if (loggerProvider is not null)
        {
            builder.ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.SetMinimumLevel(LogLevel.Information);
                logging.AddProvider(loggerProvider);
            });
        }

        builder.ConfigureTestServices(services =>
        {
            if (timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(timeProvider);
            }
        });
    }
}
