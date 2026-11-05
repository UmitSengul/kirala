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
/// istemcisine yönlendirir.
/// </summary>
public sealed class SearchApiFactory(SearchTestSettings settings) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(settings.EnvironmentName);

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Search"] = settings.MongoConnectionString,
                ["Search:DatabaseName"] = settings.DatabaseName,
                ["Search:ConsumerEnabled"] = settings.ConsumerEnabled ? "true" : "false",
                ["Search:BackfillOnStartup"] = settings.BackfillOnStartup ? "true" : "false",
                ["Search:ExchangeName"] = settings.ExchangeName,
                ["Search:QueueName"] = settings.QueueName,
                ["Search:RoutingKey"] = settings.RoutingKey,
                ["Search:DeadLetterQueueName"] = settings.DeadLetterQueueName,
                ["Search:RetryDelayMilliseconds"] = settings.RetryDelayMilliseconds.ToString(),
                ["RabbitMq:Uri"] = settings.RabbitUri,
                ["Catalog:BaseUrl"] = "http://catalog.test",
            });
        });

        if (settings.CatalogClient is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ICatalogClient>();
                services.AddSingleton(settings.CatalogClient);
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
