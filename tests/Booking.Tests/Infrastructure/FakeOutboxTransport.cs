using Kirala.Messaging.Outbox;

namespace Booking.Tests.Infrastructure;

/// <summary>AC-1/2/3/10: gerçek broker olmadan yayın akışı; hata enjeksiyonu destekler.</summary>
public sealed class FakeOutboxTransport : IOutboxTransport
{
    public List<PublishedMessage> Published { get; } = [];

    /// <summary>Bu sayı kadar çağrı <see cref="OutboxPublishException"/> ile döner (nack/hata senaryosu).</summary>
    public int FailuresRemaining { get; set; }

    public Task PublishAsync(string type, string payloadJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (FailuresRemaining > 0)
        {
            FailuresRemaining--;
            throw new OutboxPublishException($"fake broker hatası: {type}");
        }

        Published.Add(new PublishedMessage(type, payloadJson));
        return Task.CompletedTask;
    }
}

public sealed record PublishedMessage(string Type, string Payload);
