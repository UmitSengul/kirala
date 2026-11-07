using MongoDB.Driver;

namespace Search.Api.Data;

/// <summary>
/// D-P4-5: indeks yazımı ve inbox işlemleri. Akış <b>önce upsert, sonra inbox</b>: arada çökme
/// mesajın yeniden işlenmesine yol açar; upsert idempotent olduğu için yan etki doğmaz.
/// </summary>
public sealed class ItemIndexStore(MongoDbContext db)
{
    /// <summary>
    /// <c>updatedAt</c> guard'lı upsert. Mevcut doküman daha yeni/eşitse yazar; daha yeniyse
    /// dokunmaz. Eşitlik yazılır: aynı olayın yeniden teslimi indeks zamanını ilerletmez çünkü
    /// inbox kontrolü onu daha önce durdurur; guard yarış durumunda son sözü söyler.
    /// </summary>
    /// <returns>Doküman yazıldıysa <c>true</c>, daha yeni bir sürüm korunduysa <c>false</c>.</returns>
    public async Task<bool> UpsertAsync(SearchItemDocument item, CancellationToken cancellationToken)
    {
        var guard = BuildGuard(item.Id, item.UpdatedAt);
        var update = BuildUpdate(item);

        // Hızlı yol: doküman varsa ve guard geçiyorsa tek round-trip.
        var result = await db.Items.UpdateOneAsync(
            guard,
            update,
            new UpdateOptions { IsUpsert = false },
            cancellationToken);

        if (result.MatchedCount > 0)
        {
            return true;
        }

        // Doküman yoksa upsert; bu arada daha yeni bir sürüm yazıldıysa duplicate key gelir ve
        // guard'ın kararı korunur (eski olay yeni veriyi ezmez).
        try
        {
            await db.Items.UpdateOneAsync(
                guard,
                update,
                new UpdateOptions { IsUpsert = true },
                cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Code == 11000)
        {
            return false;
        }
    }

    /// <summary>
    /// D-P4-7: backfill sayfasını tek bulk write ile yazar. Guard aynıdır; yarışta daha yeni bir
    /// doküman varsa gelen duplicate-key hataları yok sayılır.
    /// </summary>
    public async Task UpsertManyAsync(
        IReadOnlyCollection<SearchItemDocument> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        var writes = items
            .Select(item => new UpdateOneModel<SearchItemDocument>(
                BuildGuard(item.Id, item.UpdatedAt),
                BuildUpdate(item))
            {
                IsUpsert = true,
            })
            .Cast<WriteModel<SearchItemDocument>>()
            .ToArray();

        try
        {
            await db.Items.BulkWriteAsync(
                writes,
                new BulkWriteOptions { IsOrdered = false },
                cancellationToken);
        }
        catch (MongoBulkWriteException exception)
            when (exception.WriteErrors.Count > 0
                && exception.WriteErrors.All(error => error.Code == 11000))
        {
            // Tüm hatalar duplicate key: dokümanlar başka bir yazıcı tarafından daha yeni
            // sürümle eklenmiş; guard kararı korunur.
        }
    }

    /// <summary>
    /// P20-A (D-P25-4): <c>item.deleted</c> için guard'lı silme. Doküman yalnız
    /// <c>updatedAt &lt;= deletedAt</c> ise silinir; arada daha yeni bir güncelleme gördüyse silme
    /// yok sayılır (olay sırası bozulsa bile yeni veri korunur).
    /// </summary>
    /// <returns>Doküman silindiyse <c>true</c>; yoksa/daha yeniyse <c>false</c>.</returns>
    public async Task<bool> DeleteAsync(
        Guid itemId,
        DateTimeOffset deletedAt,
        CancellationToken cancellationToken)
    {
        var filter = BuildGuard(itemId, deletedAt);
        var result = await db.Items.DeleteOneAsync(filter, cancellationToken);
        return result.DeletedCount > 0;
    }

    public async Task<bool> InboxContainsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var filter = Builders<InboxDocument>.Filter.Eq(document => document.Id, eventId);
        return await db.Inbox.Find(filter).Limit(1).AnyAsync(cancellationToken);
    }

    /// <summary>Inbox insert'i; <c>_id = eventId</c> tekilliği yarışta da idempotency sağlar.</summary>
    /// <returns>Yazıldıysa <c>true</c>, aynı olay zaten varsa <c>false</c>.</returns>
    public async Task<bool> TryInsertInboxAsync(InboxDocument document, CancellationToken cancellationToken)
    {
        try
        {
            await db.Inbox.InsertOneAsync(document, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Code == 11000)
        {
            return false;
        }
    }

    public Task<long> CountItemsAsync(CancellationToken cancellationToken) =>
        db.Items.CountDocumentsAsync(
            FilterDefinition<SearchItemDocument>.Empty,
            cancellationToken: cancellationToken);

    private static FilterDefinition<SearchItemDocument> BuildGuard(
        Guid itemId,
        DateTimeOffset updatedAt) =>
        Builders<SearchItemDocument>.Filter.Eq(existing => existing.Id, itemId)
        & Builders<SearchItemDocument>.Filter.Lte(existing => existing.UpdatedAt, updatedAt);

    private static UpdateDefinition<SearchItemDocument> BuildUpdate(SearchItemDocument item) =>
        Builders<SearchItemDocument>.Update
            .Set(existing => existing.MarketId, item.MarketId)
            .Set(existing => existing.Title, item.Title)
            .Set(existing => existing.VendorId, item.VendorId)
            .Set(existing => existing.Price, item.Price)
            .Set(existing => existing.ImageUrl, item.ImageUrl)
            .Set(existing => existing.UpdatedAt, item.UpdatedAt)
            .Set(existing => existing.IndexedAt, item.IndexedAt);
}
