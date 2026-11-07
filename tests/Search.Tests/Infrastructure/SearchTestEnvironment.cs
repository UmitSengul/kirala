using Search.Api.Backfill;
using Search.Api.Metrics;

namespace Search.Tests.Infrastructure;

/// <summary>
/// Bir testin tüm izole kaynakları: rastgele Mongo DB, rastgele exchange/kuyruk/DLQ, in-process
/// Search host'u ve metrik dinleyicisi. Test sonunda hepsi temizlenir (D-P4-10).
/// </summary>
public sealed class SearchTestEnvironment : IAsyncDisposable
{
    private SearchTestEnvironment(
        SearchMongoDatabase mongo,
        RabbitTestBroker? rabbit,
        SearchApiFactory factory,
        HttpClient client,
        MetricProbe metrics,
        string exchangeName,
        string queueName,
        string deadLetterQueueName)
    {
        Mongo = mongo;
        Rabbit = rabbit;
        Factory = factory;
        Client = client;
        Metrics = metrics;
        ExchangeName = exchangeName;
        QueueName = queueName;
        DeadLetterQueueName = deadLetterQueueName;
    }

    public SearchMongoDatabase Mongo { get; }

    public RabbitTestBroker? Rabbit { get; }

    public SearchApiFactory Factory { get; }

    public HttpClient Client { get; }

    public MetricProbe Metrics { get; }

    public string ExchangeName { get; }

    public string QueueName { get; }

    public string DeadLetterQueueName { get; }

    public static async Task<SearchTestEnvironment> StartAsync(
        bool consumerEnabled = true,
        bool backfillOnStartup = false,
        ICatalogClient? catalogClient = null,
        string environmentName = "Development")
    {
        var mongo = SearchMongoDatabase.Start();
        var rabbitUri = Environment.GetEnvironmentVariable(RabbitTestBroker.EnvironmentVariable);

        if (consumerEnabled && string.IsNullOrWhiteSpace(rabbitUri))
        {
            await mongo.DisposeAsync();
            throw new InvalidOperationException(
                $"{RabbitTestBroker.EnvironmentVariable} tanımlı değil; P4-B tüketici testleri " +
                "gerçek RabbitMQ ister (örn. amqp://kirala:change_me@10.200.0.2:5672/). " +
                "Sessiz skip yasak.");
        }

        var suffix = Guid.NewGuid().ToString("N")[..12];
        var exchangeName = $"kirala.events.test.{suffix}";
        var queueName = $"search.item-upserted.test.{suffix}";
        var deadLetterQueueName = queueName + ".dlq";

        RabbitTestBroker? rabbit = null;
        SearchApiFactory? factory = null;
        MetricProbe? metrics = null;

        try
        {
            if (consumerEnabled)
            {
                rabbit = await RabbitTestBroker.CreateAsync(
                    rabbitUri!,
                    exchangeName,
                    queueName,
                    deadLetterQueueName);
            }

            var settings = new SearchTestSettings(
                MongoConnectionString: mongo.ConnectionString,
                DatabaseName: mongo.DatabaseName,
                RabbitUri: rabbitUri ?? string.Empty,
                ExchangeName: exchangeName,
                QueueName: queueName,
                DeadLetterQueueName: deadLetterQueueName,
                RoutingKey: RabbitTestBroker.BindingKey,
                ConsumerEnabled: consumerEnabled,
                BackfillOnStartup: backfillOnStartup,
                RetryDelayMilliseconds: 10,
                EnvironmentName: environmentName,
                CatalogClient: catalogClient);

            // Metrik dinleyicisi host'tan önce kurulur: açılış backfill'i de yakalanır.
            metrics = new MetricProbe(
                SearchMetrics.MeterName,
                SearchMetrics.IndexedTotalName,
                SearchMetrics.DeletedTotalName,
                SearchMetrics.InboxDuplicatesTotalName,
                SearchMetrics.DlqTotalName,
                SearchMetrics.BackfillItemsTotalName);

            factory = new SearchApiFactory(settings);
            var client = factory.CreateClient();

            return new SearchTestEnvironment(
                mongo,
                rabbit,
                factory,
                client,
                metrics,
                exchangeName,
                queueName,
                deadLetterQueueName);
        }
        catch
        {
            metrics?.Dispose();

            if (factory is not null)
            {
                await factory.DisposeAsync();
            }

            if (rabbit is not null)
            {
                await rabbit.DisposeAsync();
            }

            await mongo.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        Metrics.Dispose();

        if (Rabbit is not null)
        {
            await Rabbit.DisposeAsync();
        }

        await Mongo.DisposeAsync();
    }
}
