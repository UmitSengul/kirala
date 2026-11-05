using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Kirala.Messaging.Outbox;

/// <summary>
/// D-P3b-2/3/7/D-P4-1: tek uzun ömürlü bağlantı, <c>kirala.events</c> topic/durable exchange,
/// publisher confirms. Kuyruk açmaz (kuyruk sahibi tüketicidir); gövde DB'deki JSON'un UTF-8
/// baytları olarak aynen gider. Bağlantı koparsa üstel geri çekilmeyle (1→30 sn) yeniden bağlanır;
/// onay yoksa satır yayınlanmamış kalır.
/// </summary>
public sealed class RabbitMqOutboxTransport : IOutboxTransport, IAsyncDisposable
{
    public const string ExchangeName = "kirala.events";

    private const string DefaultUri = "amqp://guest:guest@localhost:5672/";
    private const string DefaultConnectionName = "kirala-outbox";
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan InitialReconnectDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxReconnectDelay = TimeSpan.FromSeconds(30);

    private readonly IConfiguration _configuration;
    private readonly ILogger<RabbitMqOutboxTransport> _logger;
    private readonly string _connectionName;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IConnection? _connection;
    private IChannel? _channel;
    private DateTimeOffset _nextConnectAttempt = DateTimeOffset.MinValue;
    private TimeSpan _reconnectDelay = InitialReconnectDelay;
    private bool _disposed;

    /// <summary>Doğrudan kullanan testler için: bağlantı adı varsayılan kalır.</summary>
    public RabbitMqOutboxTransport(
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<RabbitMqOutboxTransport> logger)
        : this(configuration, timeProvider, logger, DefaultConnectionName)
    {
    }

    /// <summary>DI yolu: servis başına <see cref="OutboxOptions.ConnectionName"/> kullanılır.</summary>
    public RabbitMqOutboxTransport(
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<RabbitMqOutboxTransport> logger,
        IOptions<OutboxOptions> options)
        : this(
            configuration,
            timeProvider,
            logger,
            options.Value.ConnectionName is { Length: > 0 } name ? name : DefaultConnectionName)
    {
    }

    private RabbitMqOutboxTransport(
        IConfiguration configuration,
        TimeProvider timeProvider,
        ILogger<RabbitMqOutboxTransport> logger,
        string connectionName)
    {
        _configuration = configuration;
        _timeProvider = timeProvider;
        _logger = logger;
        _connectionName = connectionName;
    }

    public async Task PublishAsync(string type, string payloadJson, CancellationToken cancellationToken)
    {
        await EnsureConnectedAsync(cancellationToken);

        var channel = _channel ?? throw new OutboxPublishException("RabbitMQ kanalı hazır değil.");

        // Onay 5 sn içinde gelmezse tur biter; satır published_at null kalır (D-P3b-3).
        using var confirmTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        confirmTimeout.CancelAfter(ConfirmTimeout);

        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
        };

        try
        {
            await channel.BasicPublishAsync(
                exchange: ExchangeName,
                routingKey: type,
                mandatory: false,
                basicProperties: properties,
                body: Encoding.UTF8.GetBytes(payloadJson),
                cancellationToken: confirmTimeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await CloseAsync();
            throw new OutboxPublishException(
                $"Publisher confirm {ConfirmTimeout.TotalSeconds:0} sn içinde gelmedi: type={type}");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await CloseAsync();
            throw new OutboxPublishException($"RabbitMQ yayını başarısız: type={type}", exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await CloseAsync();
        _gate.Dispose();
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true })
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        if (now < _nextConnectAttempt)
        {
            throw new OutboxPublishException(
                $"RabbitMQ yeniden bağlanma geri çekilmesinde; sonraki deneme {(_nextConnectAttempt - now).TotalSeconds:0} sn sonra.");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_channel is { IsOpen: true })
            {
                return;
            }

            await CloseAsync();

            try
            {
                var uri = new Uri(
                    _configuration["RabbitMq:Uri"] ?? DefaultUri,
                    UriKind.Absolute);
                var factory = new ConnectionFactory
                {
                    Uri = uri,
                    RequestedConnectionTimeout = ConfirmTimeout,
                    AutomaticRecoveryEnabled = false,
                };

                _connection = await factory.CreateConnectionAsync(_connectionName, cancellationToken);
                _channel = await _connection.CreateChannelAsync(
                    new CreateChannelOptions(
                        publisherConfirmationsEnabled: true,
                        publisherConfirmationTrackingEnabled: true),
                    cancellationToken);
                await _channel.ExchangeDeclareAsync(
                    exchange: ExchangeName,
                    type: ExchangeType.Topic,
                    durable: true,
                    autoDelete: false,
                    arguments: null,
                    passive: false,
                    noWait: false,
                    cancellationToken: cancellationToken);

                _reconnectDelay = InitialReconnectDelay;
                _nextConnectAttempt = DateTimeOffset.MinValue;
                _logger.LogInformation("outbox.rabbitmq.connected exchange={Exchange}", ExchangeName);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await CloseAsync();

                var delay = _reconnectDelay;
                _nextConnectAttempt = _timeProvider.GetUtcNow() + delay;
                _reconnectDelay = TimeSpan.FromSeconds(
                    Math.Min(_reconnectDelay.TotalSeconds * 2, MaxReconnectDelay.TotalSeconds));

                throw new OutboxPublishException(
                    $"RabbitMQ bağlantısı kurulamadı; sonraki deneme {delay.TotalSeconds:0} sn sonra.",
                    exception);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task CloseAsync()
    {
        if (_channel is not null)
        {
            try
            {
                await _channel.DisposeAsync();
            }
            catch (Exception)
            {
                // Kapanmış kanalı temizlemek yeterli; asıl hata çağırana raporlanır.
            }

            _channel = null;
        }

        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync();
            }
            catch (Exception)
            {
                // Kapanmış bağlantıyı temizlemek yeterli; asıl hata çağırana raporlanır.
            }

            _connection = null;
        }
    }
}
