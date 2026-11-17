using Kirala.Messaging.Consumer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Search.Api.Admin;
using Search.Api.Backfill;
using Search.Api.Configuration;
using Search.Api.Data;
using Search.Api.Events;
using Search.Api.Items;
using Search.Api.Metrics;

namespace Search.Api;

/// <summary>
/// K1: eski <c>Search.Api</c> sürecinin modül karşılığı. DI kayıtları <see cref="AddSearch"/>,
/// uçlar <see cref="MapSearch"/>; host tek süreç/tek port çalıştırır.
/// </summary>
public static class SearchModule
{
    public const string Name = "Search";

    /// <summary>K4: aynı host'ta iki tüketici (Search + Settlement); keyed anahtar.</summary>
    private const string ConsumerKey = "search";

    public static IServiceCollection AddSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.Configure<SearchOptions>(configuration.GetSection(SearchOptions.SectionName));

        services.AddMetrics();
        services.AddSingleton<MongoDbContext>();
        services.AddSingleton<ItemIndexStore>();
        services.AddSingleton<ItemSearchQueries>();
        services.AddSingleton<SearchMetrics>();
        services.AddKeyedSingleton<IConsumerObserver>(ConsumerKey, (provider, _) =>
            provider.GetRequiredService<SearchMetrics>());

        // P20-A (D-P25-4): tek kuyruk iki item olay tipi taşır; zarf `type`'ına göre dağıtılır.
        services.AddSingleton<ItemUpsertedHandler>();
        services.AddSingleton<ItemDeletedHandler>();
        services.AddKeyedSingleton<IConsumerHandler, ItemEventDispatcher>(ConsumerKey);

        // P4-B: servis kuyruk/exchange adlarını verir; paylaşılan host mekanizmayı çalıştırır (D-P4-1).
        services.AddKeyedSingleton(ConsumerKey, (provider, _) =>
        {
            var options = provider.GetRequiredService<IOptions<SearchOptions>>().Value;
            return new RabbitMqConsumerOptions
            {
                Enabled = options.ConsumerEnabled,
                ExchangeName = options.ExchangeName,
                QueueName = options.QueueName,
                RoutingKey = options.RoutingKey,
                DeadLetterQueueName = options.DeadLetterQueueName,
                Prefetch = options.Prefetch,
                MaxAttempts = options.MaxAttempts,
                RetryDelayMilliseconds = options.RetryDelayMilliseconds,
                ConnectionName = "search-consumer",
            };
        });
        services.AddSingleton<IHostedService>(provider => new RabbitMqConsumerHost(
            provider.GetRequiredService<IConfiguration>(),
            provider.GetRequiredKeyedService<RabbitMqConsumerOptions>(ConsumerKey),
            provider.GetRequiredKeyedService<IConsumerHandler>(ConsumerKey),
            provider.GetRequiredKeyedService<IConsumerObserver>(ConsumerKey),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<RabbitMqConsumerHost>>()));
        services.AddSingleton<RabbitMqDlqReplayer>();
        services.AddHostedService<SearchIndexInitializer>();

        // D-P4-7: backfill kaynağı Catalog REST'i; testler ICatalogClient'ı değiştirir.
        // K5: in-process ICatalogClient — Catalog aynı host'a girince backfill kendine HTTP atmamalı.
        services.AddHttpClient(HttpCatalogClient.HttpClientName, (provider, client) =>
        {
            var baseUrl = provider.GetRequiredService<IConfiguration>()["Catalog:BaseUrl"]
                ?? "http://catalog:8080";
            client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        services.AddSingleton<ICatalogClient, HttpCatalogClient>();
        services.AddSingleton<CatalogBackfillService>();
        services.AddHostedService<BackfillHostedService>();

        return services;
    }

    /// <summary>Host build'inden sonra çağrılır: arama yüzeyi + Development-only DLQ replay ucu.</summary>
    public static WebApplication MapSearch(this WebApplication app)
    {
        app.MapSearchEndpoints();
        app.MapAdminEndpoints();

        return app;
    }
}
