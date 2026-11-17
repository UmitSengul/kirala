using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Search.Api.Backfill;

namespace Search.Tests.Infrastructure;

/// <summary>
/// Search host'unu test veritabanına, test exchange/kuyruğuna ve isteğe bağlı sahte Catalog
/// istemcisine yönlendirir. K1: entry point <c>Kirala.Host</c>; yalnız Search modülü açılır ve
/// açılışta <c>/health/ready</c> ile modül kapısı doğrulanır.
/// </summary>
public sealed class SearchApiFactory : WebApplicationFactory<Program>
{
    private readonly SearchTestSettings _settings;

    public SearchApiFactory(SearchTestSettings settings)
    {
        _settings = settings;

        // K1 modül kapısı: Search testleri Catalog (Postgres) modülünü açmamalı.
        using var client = CreateClient();
        ModuleGate.AssertLoaded(client, "Search");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // K1: yalnız Search modülü. UseSetting kullanılır çünkü ConfigureAppConfiguration
        // Program'ın Add aşamasından sonra uygulanır (modül seçimi orada okunur).
        builder.UseSetting("Modules:Enabled:0", "Search");
        builder.UseEnvironment(_settings.EnvironmentName);

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Search"] = _settings.MongoConnectionString,
                ["Search:DatabaseName"] = _settings.DatabaseName,
                ["Search:ConsumerEnabled"] = _settings.ConsumerEnabled ? "true" : "false",
                ["Search:BackfillOnStartup"] = _settings.BackfillOnStartup ? "true" : "false",
                ["Search:ExchangeName"] = _settings.ExchangeName,
                ["Search:QueueName"] = _settings.QueueName,
                ["Search:RoutingKey"] = _settings.RoutingKey,
                ["Search:DeadLetterQueueName"] = _settings.DeadLetterQueueName,
                ["Search:RetryDelayMilliseconds"] = _settings.RetryDelayMilliseconds.ToString(),
                ["RabbitMq:Uri"] = _settings.RabbitUri,
                ["Catalog:BaseUrl"] = "http://catalog.test",
            });
        });

        if (_settings.CatalogClient is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICatalogClient>();
                services.AddSingleton(_settings.CatalogClient);
            });
        }
    }
}

public sealed record SearchTestSettings(
    string MongoConnectionString,
    string DatabaseName,
    string RabbitUri,
    string ExchangeName,
    string QueueName,
    string DeadLetterQueueName,
    string RoutingKey,
    bool ConsumerEnabled,
    bool BackfillOnStartup,
    int RetryDelayMilliseconds,
    string EnvironmentName,
    ICatalogClient? CatalogClient);
