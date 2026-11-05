using Kirala.Messaging.Outbox;

namespace Catalog.Tests.Infrastructure;

/// <summary>AC-2: gerçek broker olmadan yayın akışı; her deneme ve başarılı onay ayrı kaydedilir.</summary>
public sealed class FakeCatalogOutboxTransport : IOutboxTransport
{
    /// <summary>Broker'a gönderilmeye çalışılan her mesaj (nack olsa da).</summary>
    public List<PublishedMessage> Attempts { get; } = [];

    /// <summary>Yalnız onaylanan (ack) mesajlar; AC-2'nin "published_at ack sonrası" kanıtı.</summary>
    public List<PublishedMessage> Published { get; } = [];

    /// <summary>Bu sayı kadar deneme <see cref="OutboxPublishException"/> ile döner (nack senaryosu).</summary>
    public int FailuresRemaining { get; set; }

    /// <summary>Onay öncesi gözlem; AC-2 DB'de <c>published_at</c> null olduğunu burada doğrular.</summary>
    public Func<PublishedMessage, Task>? BeforeAck { get; set; }

    public async Task PublishAsync(string type, string payloadJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var message = new PublishedMessage(type, payloadJson);
        Attempts.Add(message);

        if (BeforeAck is not null)
        {
            await BeforeAck(message);
        }

        if (FailuresRemaining > 0)
        {
            FailuresRemaining--;
            throw new OutboxPublishException($"fake broker hatası: {type}");
        }

        Published.Add(message);
    }
}

public sealed record PublishedMessage(string Type, string Payload);
