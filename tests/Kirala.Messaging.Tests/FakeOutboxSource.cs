using Kirala.Messaging.Outbox;

namespace Kirala.Messaging.Tests;

/// <summary>AC-4: dispatcher sırası/head-of-line için bellek içi kaynak.</summary>
internal sealed class FakeOutboxSource : IOutboxSource
{
    private readonly List<Guid> _marked = [];

    public List<OutboxMessage> Rows { get; } = [];

    public List<Guid> PublishedIds => _marked;

    public List<Guid> FailedIds { get; } = [];

    public DateTimeOffset? PublishedAt { get; private set; }

    public Task<IReadOnlyList<OutboxMessage>> ReadBatchAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var batch = Rows
            .Where(row => !_marked.Contains(row.Id))
            .OrderBy(row => row.OccurredAt)
            .ThenBy(row => row.Id)
            .Take(batchSize)
            .ToArray();

        return Task.FromResult<IReadOnlyList<OutboxMessage>>(batch);
    }

    public Task MarkPublishedAsync(
        IReadOnlyCollection<Guid> eventIds,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _marked.AddRange(eventIds);
        PublishedAt = publishedAt;
        return Task.CompletedTask;
    }

    public Task RecordFailureAsync(Guid eventId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FailedIds.Add(eventId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeOutboxTransport : IOutboxTransport
{
    public List<string> Attempts { get; } = [];

    public List<PublishedMessage> Published { get; } = [];

    public int FailuresRemaining { get; set; }

    /// <summary>Yalnız bu tipte ve <see cref="FailuresRemaining"/> > 0 iken nack üretir.</summary>
    public string? FailOnType { get; set; }

    public Task PublishAsync(string type, string payloadJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Attempts.Add(type);

        var shouldFail = FailuresRemaining > 0
            && (FailOnType is null || string.Equals(FailOnType, type, StringComparison.Ordinal));

        if (shouldFail)
        {
            FailuresRemaining--;
            throw new OutboxPublishException($"fake broker hatası: {type}");
        }

        Published.Add(new PublishedMessage(type, payloadJson));
        return Task.CompletedTask;
    }
}

internal sealed record PublishedMessage(string Type, string Payload);
