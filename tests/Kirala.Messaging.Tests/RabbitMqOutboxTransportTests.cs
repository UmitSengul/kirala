using System.Text;
using System.Text.Json;
using Kirala.Messaging.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Kirala.Messaging.Tests;

/// <summary>
/// AC-4: paylaşılan transport <c>kirala.events</c> topic exchange'ini bildirir ve mesajı
/// routing key = tip ile ulaştırır. Gerçek broker yoksa sessiz skip yok: açık hata verir.
/// </summary>
public class RabbitMqOutboxTransportTests
{
    [Fact]
    public async Task AC_4_exchange_ve_kuyruk_bildirimi()
    {
        var uri = Environment.GetEnvironmentVariable("KIRALA_TEST_RABBIT");
        if (string.IsNullOrWhiteSpace(uri))
        {
            throw new InvalidOperationException(
                "KIRALA_TEST_RABBIT tanımlı değil; AC-4 gerçek broker ister " +
                "(örn. amqp://kirala:change_me@10.200.0.2:5672/). Sessiz skip yasak.");
        }

        Assert.Equal("kirala.events", RabbitMqOutboxTransport.ExchangeName);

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

        // Exchange transport tarafından bildirilir: bu yayın 404 NOT_FOUND olsaydı kanal kapanırdı.
        // INC-42: canlı tüketici gerçek `item.upserted` anahtarına bağlı; test trafiği onu kirletmesin
        // diye yayın anahtarı test kapsamlı (`test.*`).
        await transport.PublishAsync(
            "test.warmup",
            """{"warmup":true}""",
            CancellationToken.None);

        var queue = "messaging_exchange_test_" + Guid.NewGuid().ToString("N");
        var payload = JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            type = "item.upserted",
            schemaVersion = 1,
        });

        var factory = new ConnectionFactory
        {
            Uri = new Uri(uri, UriKind.Absolute),
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
        };

        await using var connection = await factory.CreateConnectionAsync(
            "messaging-transport-test",
            CancellationToken.None);
        await using var channel = await connection.CreateChannelAsync(null, CancellationToken.None);

        try
        {
            await channel.QueueDeclareAsync(
                queue: queue,
                durable: false,
                exclusive: true,
                autoDelete: true,
                arguments: null,
                passive: false,
                noWait: false,
                cancellationToken: CancellationToken.None);

            // Topic exchange kanıtı: joker routing key ile bağlan, tam anahtarla yayınla.
            await channel.QueueBindAsync(
                queue: queue,
                exchange: RabbitMqOutboxTransport.ExchangeName,
                routingKey: "test.item.*",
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

            await transport.PublishAsync("test.item.upserted", payload, CancellationToken.None);

            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // INC-42: test trafiği gerçek `item.upserted` anahtarını kullanmaz (canlı tüketici kirletilmesin).
            Assert.Equal("test.item.upserted", message.RoutingKey);
            Assert.Equal(payload, Encoding.UTF8.GetString(message.Body.Span));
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

    [Fact]
    public async Task AC_4_transport_di_ile_cozulur()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.Configure<OutboxOptions>(_ => { });
        services.AddSingleton<IOutboxTransport, RabbitMqOutboxTransport>();

        await using var provider = services.BuildServiceProvider();
        var transport = provider.GetRequiredService<IOutboxTransport>();

        Assert.IsType<RabbitMqOutboxTransport>(transport);
    }
}
