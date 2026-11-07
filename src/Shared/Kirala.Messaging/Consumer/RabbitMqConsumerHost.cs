using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Kirala.Messaging.Consumer;

/// <summary>
/// D-P4-5/D-P4-6/D-P4-12: paylaşılan RabbitMQ tüketicisi. Exchange/kuyruk bildirimi, prefetch,
/// manuel ack, <c>attempts</c> başlığıyla yeniden deneme ve DLQ'ya taşıma burada; iş mantığı
/// <see cref="IConsumerHandler"/> içinde. Kuyruk adları servis tarafından verilir.
/// </summary>
public sealed class RabbitMqConsumerHost(
    IConfiguration configuration,
    RabbitMqConsumerOptions options,
    IConsumerHandler handler,
    IConsumerObserver observer,
    TimeProvider timeProvider,
    ILogger<RabbitMqConsumerHost> logger) : BackgroundService
{
    private const string DefaultUri = "amqp://guest:guest@localhost:5672/";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            logger.LogInformation("consumer.disabled queue={Queue}", options.QueueName);
            return;
        }

        if (string.IsNullOrWhiteSpace(options.QueueName))
        {
            logger.LogError("consumer.queue_missing");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // D-P4-12: bağlantı hatası servisi düşürmez; kısa bekleyip yeniden bağlanır.
                logger.LogError(exception, "consumer.connection_failed queue={Queue}", options.QueueName);
            }

            try
            {
                var delay = TimeSpan.FromSeconds(Math.Max(1, options.ReconnectDelaySeconds));
                await Task.Delay(delay, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(configuration["RabbitMq:Uri"] ?? DefaultUri, UriKind.Absolute),
            RequestedConnectionTimeout = ConnectTimeout,
            AutomaticRecoveryEnabled = false,
        };

        await using var connection = await factory.CreateConnectionAsync(
            options.ConnectionName,
            cancellationToken);

        // Tüketim kanalı auto-ack kapalı; yayın kanalı publisher confirm açar. Yeniden deneme
        // mesajını kaybetmemek için publish onayı ack'ten önce beklenir.
        await using var consumeChannel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: false,
                publisherConfirmationTrackingEnabled: false),
            cancellationToken);

        await using var publishChannel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true),
            cancellationToken);

        await consumeChannel.ExchangeDeclareAsync(
            exchange: options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            passive: false,
            noWait: false,
            cancellationToken: cancellationToken);

        await consumeChannel.QueueDeclareAsync(
            queue: options.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            passive: false,
            noWait: false,
            cancellationToken: cancellationToken);

        // DLQ ayrı kalıcı kuyruk; tüketicisi yoktur (D-P4-6).
        await consumeChannel.QueueDeclareAsync(
            queue: options.EffectiveDeadLetterQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            passive: false,
            noWait: false,
            cancellationToken: cancellationToken);

        // D-P26-7: kuyruk her etkin anahtara bağlanır. Tek anahtar kullanan servisler için
        // EffectiveRoutingKeys geriye uyumlu olarak RoutingKey'i döndürür.
        var routingKeys = options.EffectiveRoutingKeys.Count > 0
            ? options.EffectiveRoutingKeys
            : [options.RoutingKey];

        foreach (var routingKey in routingKeys)
        {
            await consumeChannel.QueueBindAsync(
                queue: options.QueueName,
                exchange: options.ExchangeName,
                routingKey: routingKey,
                arguments: null,
                noWait: false,
                cancellationToken: cancellationToken);
        }

        await consumeChannel.BasicQosAsync(
            prefetchSize: 0,
            prefetchCount: options.Prefetch,
            global: false,
            cancellationToken: cancellationToken);

        var shutdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        consumeChannel.ChannelShutdownAsync += (_, args) =>
        {
            shutdown.TrySetResult();
            return Task.CompletedTask;
        };

        var consumer = new AsyncEventingBasicConsumer(consumeChannel);
        consumer.ReceivedAsync += (_, args) =>
            OnReceivedAsync(consumeChannel, publishChannel, args, cancellationToken);

        await consumeChannel.BasicConsumeAsync(
            queue: options.QueueName,
            autoAck: false,
            consumerTag: string.Empty,
            noLocal: false,
            exclusive: false,
            arguments: null,
            consumer: consumer,
            cancellationToken: cancellationToken);

        logger.LogInformation(
            "consumer.started queue={Queue} exchange={Exchange} routingKeys={RoutingKeys} prefetch={Prefetch}",
            options.QueueName,
            options.ExchangeName,
            string.Join(",", routingKeys),
            options.Prefetch);

        var cancelled = Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        var completed = await Task.WhenAny(cancelled, shutdown.Task);

        if (completed == shutdown.Task)
        {
            throw new InvalidOperationException(
                $"RabbitMQ tüketici kanalı kapandı: queue={options.QueueName}");
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task OnReceivedAsync(
        IChannel consumeChannel,
        IChannel publishChannel,
        BasicDeliverEventArgs args,
        CancellationToken cancellationToken)
    {
        try
        {
            await ProcessAsync(consumeChannel, publishChannel, args, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Kapanışta mesaj unacked kalır; kanal kapanınca broker yeniden teslim eder.
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "consumer.delivery_failed queue={Queue} deliveryTag={DeliveryTag}",
                options.QueueName,
                args.DeliveryTag);

            try
            {
                await consumeChannel.BasicNackAsync(
                    args.DeliveryTag,
                    multiple: false,
                    requeue: true,
                    CancellationToken.None);
            }
            catch (Exception nackException)
            {
                logger.LogWarning(
                    nackException,
                    "consumer.nack_failed queue={Queue} deliveryTag={DeliveryTag}",
                    options.QueueName,
                    args.DeliveryTag);
            }
        }
    }

    private async Task ProcessAsync(
        IChannel consumeChannel,
        IChannel publishChannel,
        BasicDeliverEventArgs args,
        CancellationToken cancellationToken)
    {
        var attempts = ReadAttempts(args.BasicProperties.Headers);

        try
        {
            var result = await handler.HandleAsync(args.Body, cancellationToken);

            if (result == ConsumerHandlingResult.Duplicate)
            {
                logger.LogInformation(
                    "consumer.duplicate queue={Queue} eventId={EventId}",
                    options.QueueName,
                    args.BasicProperties.MessageId);
            }

            await consumeChannel.BasicAckAsync(args.DeliveryTag, multiple: false, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var nextAttempts = attempts + 1;
            var reason = Describe(exception);

            if (nextAttempts >= options.MaxAttempts)
            {
                // D-P4-6: üçüncü hatada DLQ; ana kuyruk akmaya devam eder.
                await PublishAsync(
                    publishChannel,
                    options.EffectiveDeadLetterQueueName,
                    args,
                    nextAttempts,
                    reason,
                    isDeadLetter: true,
                    cancellationToken);

                await consumeChannel.BasicAckAsync(args.DeliveryTag, multiple: false, cancellationToken);

                observer.OnDeadLettered(options.QueueName, reason);

                logger.LogWarning(
                    "consumer.dead_lettered queue={Queue} dlq={Dlq} attempts={Attempts} reason={Reason}",
                    options.QueueName,
                    options.EffectiveDeadLetterQueueName,
                    nextAttempts,
                    reason);
                return;
            }

            if (options.RetryDelayMilliseconds > 0)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(options.RetryDelayMilliseconds),
                    timeProvider,
                    cancellationToken);
            }

            await PublishAsync(
                publishChannel,
                options.QueueName,
                args,
                nextAttempts,
                reason,
                isDeadLetter: false,
                cancellationToken);

            await consumeChannel.BasicAckAsync(args.DeliveryTag, multiple: false, cancellationToken);

            logger.LogWarning(
                "consumer.retry queue={Queue} attempts={Attempts} reason={Reason}",
                options.QueueName,
                nextAttempts,
                reason);
        }
    }

    private ValueTask PublishAsync(
        IChannel channel,
        string targetQueue,
        BasicDeliverEventArgs args,
        int attempts,
        string reason,
        bool isDeadLetter,
        CancellationToken cancellationToken)
    {
        var headers = CopyHeaders(args.BasicProperties.Headers);
        headers["attempts"] = attempts;

        if (isDeadLetter)
        {
            // Teşhis: mesaj hangi ana kuyruktan geldi ve neden DLQ'ya düştü (D-P4-12).
            headers["x-original-queue"] = options.QueueName;
            headers["x-reason"] = reason;
        }

        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = args.BasicProperties.ContentType ?? "application/json",
            ContentEncoding = args.BasicProperties.ContentEncoding,
            MessageId = args.BasicProperties.MessageId,
            Type = args.BasicProperties.Type,
            CorrelationId = args.BasicProperties.CorrelationId,
            Headers = headers,
        };

        // Varsayılan exchange + kuyruk adı: yeniden deneme ve DLQ aynı mekanizmayı kullanır.
        return channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: targetQueue,
            mandatory: false,
            basicProperties: properties,
            body: args.Body,
            cancellationToken: cancellationToken);
    }

    private static Dictionary<string, object?> CopyHeaders(IDictionary<string, object?>? headers)
    {
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (headers is null)
        {
            return copy;
        }

        foreach (var pair in headers)
        {
            copy[pair.Key] = pair.Value;
        }

        return copy;
    }

    private static int ReadAttempts(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue("attempts", out var value))
        {
            return 0;
        }

        return value switch
        {
            int intValue => intValue,
            long longValue => (int)Math.Min(longValue, int.MaxValue),
            short shortValue => shortValue,
            byte byteValue => byteValue,
            sbyte sbyteValue => sbyteValue,
            uint uintValue => (int)Math.Min(uintValue, int.MaxValue),
            string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                => parsed,
            byte[] bytes when int.TryParse(
                Encoding.UTF8.GetString(bytes),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsed) => parsed,
            _ => 0,
        };
    }

    private static string Describe(Exception exception)
    {
        var message = exception.GetType().Name + ": " + exception.Message;
        return message.Length <= 500 ? message : message[..500];
    }
}
