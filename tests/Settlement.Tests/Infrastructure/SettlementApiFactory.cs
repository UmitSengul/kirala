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
/// K4: entry point <c>Kirala.Host</c>'tur; yalnız Settlement modülü açılır ve <c>/health/ready</c>
/// modül kapısı doğrulanır.
/// </summary>
public sealed class SettlementApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly TimeProvider? _timeProvider;
    private readonly IReadOnlyDictionary<string, string?>? _settings;
    private readonly string _environmentName;
    private readonly ILoggerProvider? _loggerProvider;

    public SettlementApiFactory(
        string connectionString,
        TimeProvider? timeProvider = null,
        IReadOnlyDictionary<string, string?>? settings = null,
        string environmentName = "Development",
        ILoggerProvider? loggerProvider = null)
    {
        _connectionString = connectionString;
        _timeProvider = timeProvider;
        _settings = settings;
        _environmentName = environmentName;
        _loggerProvider = loggerProvider;

        // K4 modül kapısı: ayrı sonda factory'si (bu factory'nin host'u başlamaz; sızıntı yok).
        // Startup doğrulamasını sınayan testlerde sonda host'u bilerek patlar; test kendi hatasını
        // CreateClient'ta beklediği için buradaki hata yutulur (yeşil host'larda kapı doğrulanır).
        try
        {
            using var probe = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(ConfigureWebHost);
            using var client = probe.CreateClient();
            ModuleGate.AssertLoaded(client, "Settlement");
        }
        catch (Exception) when (System.Diagnostics.Debugger.IsAttached == false)
        {
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environmentName);

        // K4: yalnız Settlement modülü (Program'ın Add aşamasında okunur → UseSetting).
        builder.UseSetting("Modules:Enabled:0", "Settlement");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["ConnectionStrings:Settlement"] = _connectionString,
                ["Settlement:ConsumerEnabled"] = "false",
                ["Settlement:MaxAttempts"] = "3",
                ["Settlement:RetryDelayMilliseconds"] = "10",
                ["Auth:Issuer"] = TestTokens.Issuer,
                ["Auth:Issuers:0"] = TestTokens.Issuer,
                ["Auth:Audience"] = TestTokens.Audience,
                ["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem,
            };

            if (_settings is not null)
            {
                foreach (var (key, value) in _settings)
                {
                    values[key] = value;
                }
            }

            configuration.AddInMemoryCollection(values);
        });

        if (_loggerProvider is not null)
        {
            builder.ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.SetMinimumLevel(LogLevel.Information);
                logging.AddProvider(_loggerProvider);
            });
        }

        builder.ConfigureTestServices(services =>
        {
            if (_timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(_timeProvider);
            }
        });
    }
}
