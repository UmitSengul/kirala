using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Kirala.Messaging.Consumer;

/// <summary>
/// D-P4-6: DLQ'daki mesajları ana kuyruğa geri oynatır. <c>attempts</c> sıfırlanır (plan tuzağı:
/// bozuk mesaj süresiz dönebilir; uç yalnız Development'ta açıktır). Mesajlar tek tek alınır,
/// publish onayından sonra DLQ'daki kopya ack edilir; publish başarısızsa mesaj DLQ'da kalır.
/// </summary>
public sealed class RabbitMqDlqReplayer(
    IConfiguration configuration,
    ILogger<RabbitMqDlqReplayer> logger)
{
    private const string DefaultUri = "amqp://guest:guest@localhost:5672/";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    public async Task<int> ReplayAllAsync(
        string deadLetterQueue,
        string mainQueue,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deadLetterQueue) || string.IsNullOrWhiteSpace(mainQueue))
        {
            throw new InvalidOperationException("DLQ ve ana kuyruk adları tanımlı olmalıdır.");
        }

        var factory = new ConnectionFactory
        {
            Uri = new Uri(configuration["RabbitMq:Uri"] ?? DefaultUri, UriKind.Absolute),
            RequestedConnectionTimeout = ConnectTimeout,
            AutomaticRecoveryEnabled = false,
        };

        await using var connection = await factory.CreateConnectionAsync(
            "search-dlq-replay",
            cancellationToken);

        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true),
            cancellationToken);

        await channel.QueueDeclareAsync(
            queue: deadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            passive: false,
            noWait: false,
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            queue: mainQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            passive: false,
            noWait: false,
            cancellationToken: cancellationToken);

        var replayed = 0;

        while (true)
        {
            var message = await channel.BasicGetAsync(
                queue: deadLetterQueue,
                autoAck: false,
                cancellationToken: cancellationToken);

            if (message is null)
            {
                break;
            }

            try
            {
                var headers = CopyHeaders(message.BasicProperties.Headers);
                headers["attempts"] = 0;
                headers.Remove("x-original-queue");
                headers.Remove("x-reason");

                var properties = new BasicProperties
                {
                    Persistent = true,
                    ContentType = message.BasicProperties.ContentType ?? "application/json",
                    ContentEncoding = message.BasicProperties.ContentEncoding,
                    MessageId = message.BasicProperties.MessageId,
                    Type = message.BasicProperties.Type,
                    CorrelationId = message.BasicProperties.CorrelationId,
                    Headers = headers,
                };

                await channel.BasicPublishAsync(
                    exchange: string.Empty,
                    routingKey: mainQueue,
                    mandatory: false,
                    basicProperties: properties,
                    body: message.Body,
                    cancellationToken: cancellationToken);

                await channel.BasicAckAsync(message.DeliveryTag, multiple: false, cancellationToken);
                replayed++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Onaysız mesaj kanal kapanınca DLQ'ya geri döner; sayaç artmaz.
                logger.LogError(
                    exception,
                    "dlq.replay.publish_failed dlq={Dlq} mainQueue={Queue} deliveryTag={DeliveryTag}",
                    deadLetterQueue,
                    mainQueue,
                    message.DeliveryTag);
                throw;
            }
        }

        logger.LogInformation(
            "dlq.replay.completed dlq={Dlq} mainQueue={Queue} replayed={Replayed}",
            deadLetterQueue,
            mainQueue,
            replayed);

        return replayed;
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
}
