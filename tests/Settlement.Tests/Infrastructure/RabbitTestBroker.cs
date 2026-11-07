using System.Diagnostics;
using System.Globalization;
using System.Text;
using RabbitMQ.Client;

namespace Settlement.Tests.Infrastructure;

/// <summary>
/// Test başına rastgele son ekli exchange/kuyruk/DLQ. Kuyruk host başlamadan iki anahtara
/// (<c>booking.confirmed</c> + <c>payment.refunded</c>) bağlanır; yayınlanan mesaj tüketici hazır
/// olmadan da kaybolmaz. Test bitince kuyruklar silinir (Search P4-B deseni).
/// </summary>
public sealed class RabbitTestBroker : IAsyncDisposable
{
    public const string EnvironmentVariable = "KIRALA_TEST_RABBIT";

    public const string BookingConfirmedKey = "booking.confirmed";
    public const string PaymentRefundedKey = "payment.refunded";
    public const string PaymentCapturedKey = "payment.captured";

    public static readonly string[] BindingKeys = [BookingConfirmedKey, PaymentRefundedKey];

    private readonly IConnection _connection;
    private readonly IChannel _channel;

    private RabbitTestBroker(
        IConnection connection,
        IChannel channel,
        string exchangeName,
        string queueName,
        string deadLetterQueueName)
    {
        _connection = connection;
        _channel = channel;
        ExchangeName = exchangeName;
        QueueName = queueName;
        DeadLetterQueueName = deadLetterQueueName;
    }

    public string ExchangeName { get; }

    public string QueueName { get; }

    public string DeadLetterQueueName { get; }

    public static async Task<RabbitTestBroker> CreateAsync(
        string uri,
        string exchangeName,
        string queueName,
        string deadLetterQueueName)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(uri, UriKind.Absolute),
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            AutomaticRecoveryEnabled = false,
        };

        var connection = await factory.CreateConnectionAsync("settlement-tests", CancellationToken.None);

        try
        {
            var channel = await connection.CreateChannelAsync(
                new CreateChannelOptions(
                    publisherConfirmationsEnabled: true,
                    publisherConfirmationTrackingEnabled: true),
                CancellationToken.None);

            await channel.ExchangeDeclareAsync(
                exchange: exchangeName,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                passive: false,
                noWait: false,
                cancellationToken: CancellationToken.None);

            await channel.QueueDeclareAsync(
                queue: queueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                passive: false,
                noWait: false,
                cancellationToken: CancellationToken.None);

            await channel.QueueDeclareAsync(
                queue: deadLetterQueueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                passive: false,
                noWait: false,
                cancellationToken: CancellationToken.None);

            foreach (var bindingKey in BindingKeys)
            {
                await channel.QueueBindAsync(
                    queue: queueName,
                    exchange: exchangeName,
                    routingKey: bindingKey,
                    arguments: null,
                    noWait: false,
                    cancellationToken: CancellationToken.None);
            }

            return new RabbitTestBroker(connection, channel, exchangeName, queueName, deadLetterQueueName);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public Task PublishBookingConfirmedAsync(
        ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, object?>? headers = null)
        => PublishAsync(BookingConfirmedKey, body, headers);

    public Task PublishPaymentRefundedAsync(
        ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, object?>? headers = null)
        => PublishAsync(PaymentRefundedKey, body, headers);

    /// <summary>AC-9: Settlement kuyruğu bu anahtara bağlı değildir; mesaj hiç teslim edilmemeli.</summary>
    public Task PublishPaymentCapturedAsync(
        ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, object?>? headers = null)
        => PublishAsync(PaymentCapturedKey, body, headers);

    public async Task PublishAsync(
        string routingKey,
        ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, object?>? headers = null)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
        };

        if (headers is not null)
        {
            properties.Headers = new Dictionary<string, object?>(headers, StringComparer.Ordinal);
        }

        await _channel.BasicPublishAsync(
            exchange: ExchangeName,
            routingKey: routingKey,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: CancellationToken.None);
    }

    public Task PublishToDeadLetterAsync(
        ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, object?>? headers = null)
        => PublishAsyncToQueueAsync(DeadLetterQueueName, body, headers);

    public async Task<BasicGetResult> GetFromDeadLetterAsync(TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();

        while (stopwatch.Elapsed < timeout)
        {
            var message = await _channel.BasicGetAsync(
                queue: DeadLetterQueueName,
                autoAck: true,
                cancellationToken: CancellationToken.None);

            if (message is not null)
            {
                return message;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException(
            $"DLQ'da mesaj yok: queue={DeadLetterQueueName} timeout={timeout.TotalSeconds:0}s");
    }

    public static string? ReadHeaderString(
        IDictionary<string, object?>? headers,
        string name)
    {
        if (headers is null || !headers.TryGetValue(name, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            string text => text,
            byte[] bytes => Encoding.UTF8.GetString(bytes),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };
    }

    public static int ReadHeaderInt(
        IDictionary<string, object?>? headers,
        string name)
    {
        if (headers is null || !headers.TryGetValue(name, out var value) || value is null)
        {
            throw new InvalidOperationException($"DLQ mesajında '{name}' başlığı yok.");
        }

        return value switch
        {
            int intValue => intValue,
            long longValue => checked((int)longValue),
            short shortValue => shortValue,
            byte byteValue => byteValue,
            sbyte sbyteValue => sbyteValue,
            uint uintValue => checked((int)uintValue),
            string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                => parsed,
            byte[] bytes when int.TryParse(
                Encoding.UTF8.GetString(bytes),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsed) => parsed,
            _ => throw new InvalidOperationException(
                $"DLQ mesajında '{name}' başlığı sayı değil: {value.GetType().Name}"),
        };
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _channel.QueueDeleteAsync(
                QueueName,
                ifUnused: false,
                ifEmpty: false,
                noWait: false,
                CancellationToken.None);

            await _channel.QueueDeleteAsync(
                DeadLetterQueueName,
                ifUnused: false,
                ifEmpty: false,
                noWait: false,
                CancellationToken.None);

            await _channel.ExchangeDeleteAsync(
                ExchangeName,
                ifUnused: false,
                noWait: false,
                CancellationToken.None);
        }
        catch (Exception)
        {
            // Kuyruk zaten yoksa asıl test hatası gölgelenmez.
        }
        finally
        {
            await _channel.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private async Task PublishAsyncToQueueAsync(
        string queueName,
        ReadOnlyMemory<byte> body,
        IReadOnlyDictionary<string, object?>? headers)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
        };

        if (headers is not null)
        {
            properties.Headers = new Dictionary<string, object?>(headers, StringComparer.Ordinal);
        }

        await _channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: queueName,
            mandatory: false,
            basicProperties: properties,
            body: body,
            cancellationToken: CancellationToken.None);
    }
}
