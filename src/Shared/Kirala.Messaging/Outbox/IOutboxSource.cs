namespace Kirala.Messaging.Outbox;

/// <summary>
/// D-P4-1: servise özgü EF sorguları bu arayüzün arkasında kalır. Paylaşılan dispatcher yalnız
/// bu üç işlemi bilir; Booking/Payment/Catalog kendi <c>DbContext</c>'iyle implemente eder.
/// </summary>
public interface IOutboxSource
{
    /// <summary>
    /// Yayınlanmamış satırları <c>occurred_at</c> (eşitlikte <c>id</c>) sırasıyla, en fazla
    /// <paramref name="batchSize"/> adet okur. Sorgu <c>AsNoTracking</c> olmalıdır.
    /// </summary>
    Task<IReadOnlyList<OutboxMessage>> ReadBatchAsync(int batchSize, CancellationToken cancellationToken);

    /// <summary>
    /// Broker onayı alınan satırları işaretler. Yalnız hâlâ yayınlanmamış (<c>published_at IS NULL</c>)
    /// satırlar güncellenir; böylece geç gelen bir tur onaylı satırı geriye çekmez.
    /// </summary>
    Task MarkPublishedAsync(
        IReadOnlyCollection<Guid> eventIds,
        DateTimeOffset publishedAt,
        CancellationToken cancellationToken);

    /// <summary>Yayın onayı alınamayan satırın deneme sayacını artırır; satır yayınlanmamış kalır.</summary>
    Task RecordFailureAsync(Guid eventId, CancellationToken cancellationToken);
}
