using Settlement.Api.Metrics;

namespace Settlement.Tests.Infrastructure;

/// <summary>
/// Bir tüketici testinin tüm izole kaynakları: rastgele Postgres DB, rastgele exchange/kuyruk/DLQ,
/// in-process Settlement host'u ve metrik dinleyicisi. Test sonunda hepsi temizlenir.
/// </summary>
public sealed class SettlementTestEnvironment : IAsyncDisposable
{
    private SettlementTestEnvironment(
        SettlementDatabase database,
        RabbitTestBroker? rabbit,
        SettlementApiFactory factory,
        HttpClient client,
        MetricProbe metrics,
        RecordingLoggerProvider logs,
        string exchangeName,
        string queueName,
        string deadLetterQueueName)
    {
        Database = database;
        Rabbit = rabbit;
        Factory = factory;
        Client = client;
        Metrics = metrics;
        Logs = logs;
        ExchangeName = exchangeName;
        QueueName = queueName;
        DeadLetterQueueName = deadLetterQueueName;
    }

    public SettlementDatabase Database { get; }

    public RabbitTestBroker? Rabbit { get; }

    public SettlementApiFactory Factory { get; }

    public HttpClient Client { get; }

    public MetricProbe Metrics { get; }

    public RecordingLoggerProvider Logs { get; }

    public string ExchangeName { get; }

    public string QueueName { get; }

    public string DeadLetterQueueName { get; }

    public static async Task<SettlementTestEnvironment> StartAsync(
        bool consumerEnabled = true,
        Action<Dictionary<string, string?>>? configure = null)
    {
        var database = await SettlementDatabase.StartAsync();
        var rabbitUri = Environment.GetEnvironmentVariable(RabbitTestBroker.EnvironmentVariable);

        if (consumerEnabled && string.IsNullOrWhiteSpace(rabbitUri))
        {
            await database.DisposeAsync();
            throw new InvalidOperationException(
                $"{RabbitTestBroker.EnvironmentVariable} tanımlı değil; Settlement tüketici testleri " +
                "gerçek RabbitMQ ister (örn. amqp://kirala:change_me@10.200.0.2:5672/). Sessiz skip yasak.");
        }

        var suffix = Guid.NewGuid().ToString("N")[..12];
        var exchangeName = $"kirala.events.test.{suffix}";
        var queueName = $"settlement.events.test.{suffix}";
        var deadLetterQueueName = queueName + ".dlq";

        RabbitTestBroker? rabbit = null;
        SettlementApiFactory? factory = null;
        MetricProbe? metrics = null;
        var logs = new RecordingLoggerProvider();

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

            // Metrik dinleyicisi host'tan önce kurulur: ilk işlenen olay da yakalanır.
            metrics = new MetricProbe(
                SettlementMetrics.MeterName,
                SettlementMetrics.SaleRecordedTotalName,
                SettlementMetrics.RefundRecordedTotalName,
                SettlementMetrics.DuplicateTotalName,
                SettlementMetrics.RejectedTotalName);

            var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Settlement:ConsumerEnabled"] = consumerEnabled ? "true" : "false",
                ["Settlement:ExchangeName"] = exchangeName,
                ["Settlement:QueueName"] = queueName,
                ["Settlement:DeadLetterQueueName"] = deadLetterQueueName,
                ["Settlement:RoutingKeys:0"] = RabbitTestBroker.BookingConfirmedKey,
                ["Settlement:RoutingKeys:1"] = RabbitTestBroker.PaymentRefundedKey,
                ["Settlement:MaxAttempts"] = "3",
                ["Settlement:RetryDelayMilliseconds"] = "10",
                ["RabbitMq:Uri"] = rabbitUri ?? string.Empty,
            };

            configure?.Invoke(settings);

            factory = new SettlementApiFactory(
                database.ConnectionString,
                timeProvider: null,
                settings: settings,
                loggerProvider: logs);

            var client = factory.CreateClient();

            return new SettlementTestEnvironment(
                database,
                rabbit,
                factory,
                client,
                metrics,
                logs,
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

            await database.DisposeAsync();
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

        await Database.DisposeAsync();
    }
}
