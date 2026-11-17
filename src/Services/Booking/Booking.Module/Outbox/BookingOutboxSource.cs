using Booking.Api.Data;
using Kirala.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using SharedOutboxMessage = Kirala.Messaging.Outbox.OutboxMessage;

namespace Booking.Api.Outbox;

/// <summary>
/// D-P4-1: Booking'in servise özgü EF sorguları. Paylaşılan <see cref="OutboxDispatcher"/> yalnız
/// bu üç işlemi çağırır; sorgu/eşikler P3b'deki hâliyle aynıdır.
/// </summary>
public sealed class BookingOutboxSource(BookingDbContext db) : IOutboxSource
{
    public async Task<IReadOnlyList<SharedOutboxMessage>> ReadBatchAsync(
        int batchSize,
        CancellationToken cancellationToken)
    {
        var rows = await db.OutboxMessages
            .AsNoTracking()
            .Where(message => message.PublishedAt == null)
            .OrderBy(message => message.OccurredAt)
            .ThenBy(message => message.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        return rows
            .Select(message => new SharedOutboxMessage(
                message.Id,
                message.Type,
                message.Payload,
                message.OccurredAt,
                message.Attempts))
            .ToArray();
    }

    public async Task MarkPublishedAsync(
        IReadOnlyCollection<Guid> eventIds,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0)
        {
            return;
        }

        var ids = eventIds as Guid[] ?? eventIds.ToArray();

        await db.OutboxMessages
            .Where(message => ids.Contains(message.Id) && message.PublishedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(message => message.PublishedAt, publishedAt),
                cancellationToken);
    }

    public Task RecordFailureAsync(Guid eventId, CancellationToken cancellationToken) =>
        db.OutboxMessages
            .Where(message => message.Id == eventId && message.PublishedAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(message => message.Attempts, message => message.Attempts + 1),
                cancellationToken);
}
