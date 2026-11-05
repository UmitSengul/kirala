using System.Text;
using System.Text.Json;
using Kirala.Messaging.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Booking.Tests;

/// <summary>
/// AC-9: gerçek broker. <c>kirala.events</c>'e bağlı tekil kuyruğa <c>booking.confirmed</c>
/// routing key'i ile ulaşır; gövde <c>eventId</c>/<c>type</c>/<c>schemaVersion</c> taşır.
/// <see cref="KIRALA_TEST_RABBIT"/> yoksa sessiz skip yok: test açık hata verir.
/// </summary>
public class RabbitMqOutboxTransportTests
{
    [Fact]
    public async Task AC_9_mesaj_kuyuga_ulasir()
    {
        var uri = Environment.GetEnvironmentVariable("KIRALA_TEST_RABBIT");
        if (string.IsNullOrWhiteSpace(uri))
        {
            throw new InvalidOperationException(
                "KIRALA_TEST_RABBIT tanımlı değil; AC-9 gerçek broker ister " +
                "(örn. amqp://kirala:change_me@10.200.0.2:5672/). Sessiz skip yasak.");
        }

        var queue = "booking_outbox_test_" + Guid.NewGuid().ToString("N");
        var eventId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new
        {
            eventId,
            type = "booking.confirmed",
            schemaVersion = 1,
            occurredAt = DateTimeOffset.UnixEpoch,
            producer = "booking",
            traceId = "trace-ac9",
            payload = new { bookingId = Guid.NewGuid() },
        });

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RabbitMq:Uri"] = uri,
            })
            .Build();

        await using var transport = new RabbitMqOutboxTransport(
            configuration,
            TimeProvider.System,
            NullLogger<RabbitMqOutboxTransport>.Instance);

        var factory = new ConnectionFactory
        {
            Uri = new Uri(uri, UriKind.Absolute),
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
        };

        await using var connection = await factory.CreateConnectionAsync(
            "booking-outbox-test",
            CancellationToken.None);
        await using var channel = await connection.CreateChannelAsync(null, CancellationToken.None);

        try
        {
            await channel.ExchangeDeclareAsync(
                exchange: RabbitMqOutboxTransport.ExchangeName,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                passive: false,
                noWait: false,
                cancellationToken: CancellationToken.None);

            await channel.QueueDeclareAsync(
                queue: queue,
                durable: false,
                exclusive: true,
                autoDelete: true,
                arguments: null,
                passive: false,
                noWait: false,
                cancellationToken: CancellationToken.None);

            await channel.QueueBindAsync(
                queue: queue,
                exchange: RabbitMqOutboxTransport.ExchangeName,
                routingKey: "booking.confirmed",
                arguments: null,
                noWait: false,
                cancellationToken: CancellationToken.None);

            var received = new TaskCompletionSource<BasicDeliverEventArgs>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, args) =>
            {
                received.TrySetResult(args);
                return Task.CompletedTask;
            };

            await channel.BasicConsumeAsync(
                queue: queue,
                autoAck: true,
                consumerTag: string.Empty,
                noLocal: false,
                exclusive: false,
                arguments: null,
                consumer: consumer,
                cancellationToken: CancellationToken.None);

            await transport.PublishAsync("booking.confirmed", payload, CancellationToken.None);

            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal("booking.confirmed", message.RoutingKey);

            var body = Encoding.UTF8.GetString(message.Body.Span);
            Assert.Equal(payload, body);

            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;

            Assert.Equal(eventId, root.GetProperty("eventId").GetGuid());
            Assert.Equal("booking.confirmed", root.GetProperty("type").GetString());
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        }
        finally
        {
            try
            {
                await channel.QueueDeleteAsync(
                    queue: queue,
                    ifUnused: false,
                    ifEmpty: false,
                    noWait: false,
                    cancellationToken: CancellationToken.None);
            }
            catch (Exception)
            {
                // Kuyruk zaten silinmişse asıl test hatası raporlanır.
            }
        }
    }
}
