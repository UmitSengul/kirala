using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Options;
using Search.Api;
using Search.Api.Admin;
using Search.Api.Backfill;
using Search.Api.Configuration;
using Search.Api.Data;
using Search.Api.Events;
using Search.Api.Items;
using Search.Api.Metrics;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<SearchOptions>(builder.Configuration.GetSection(SearchOptions.SectionName));

builder.Services.AddMetrics();
builder.Services.AddSingleton<MongoDbContext>();
builder.Services.AddSingleton<ItemIndexStore>();
builder.Services.AddSingleton<ItemSearchQueries>();
builder.Services.AddSingleton<SearchMetrics>();
builder.Services.AddSingleton<IConsumerObserver>(services =>
    services.GetRequiredService<SearchMetrics>());

// P20-A (D-P25-4): tek kuyruk iki item olay tipi taşır; zarf `type`'ına göre dağıtılır.
builder.Services.AddSingleton<ItemUpsertedHandler>();
builder.Services.AddSingleton<ItemDeletedHandler>();
builder.Services.AddSingleton<IConsumerHandler, ItemEventDispatcher>();

// P4-B: servis kuyruk/exchange adlarını verir; paylaşılan host mekanizmayı çalıştırır (D-P4-1).
builder.Services.AddSingleton(services =>
{
    var options = services.GetRequiredService<IOptions<SearchOptions>>().Value;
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
builder.Services.AddHostedService<RabbitMqConsumerHost>();
builder.Services.AddSingleton<RabbitMqDlqReplayer>();
builder.Services.AddHostedService<SearchIndexInitializer>();

// D-P4-7: backfill kaynağı Catalog REST'i; testler ICatalogClient'ı değiştirir.
builder.Services.AddHttpClient(HttpCatalogClient.HttpClientName, (services, client) =>
{
    var baseUrl = services.GetRequiredService<IConfiguration>()["Catalog:BaseUrl"]
        ?? "http://catalog:8080";
    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddSingleton<ICatalogClient, HttpCatalogClient>();
builder.Services.AddSingleton<CatalogBackfillService>();
builder.Services.AddHostedService<BackfillHostedService>();

var app = builder.Build();

// P4-C compose healthcheck'i için liveness; Mongo/Rabbit bağımlılığı yok.
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapSearchEndpoints();
app.MapAdminEndpoints();

app.Run();

public partial class Program { }
