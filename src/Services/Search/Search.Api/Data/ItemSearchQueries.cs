using MongoDB.Driver;

namespace Search.Api.Data;

/// <summary>
/// D-P4-8: arama API'sinin okuma tarafı. Metin araması <c>title</c> üzerindeki <c>$text</c>
/// indeksini kullanır (D-P4-4); <c>q</c> boşsa yalnız pazar filtresi uygulanır.
/// </summary>
public sealed class ItemSearchQueries(MongoDbContext db)
{
    /// <summary>
    /// Pazara göre filtreli, <c>updatedAt</c> azalan sayfa. <c>totalCount</c> filtrenin tamamıdır
    /// (sayfadan bağımsız); <c>q</c> doluysa metin araması pazar filtresiyle birleşir.
    /// </summary>
    public async Task<ItemSearchResult> SearchAsync(
        string market,
        string? q,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var filters = new List<FilterDefinition<SearchItemDocument>>
        {
            Builders<SearchItemDocument>.Filter.Eq(item => item.MarketId, market),
        };

        if (!string.IsNullOrWhiteSpace(q))
        {
            // D-P4-4: $text; indeks MongoDbContext.EnsureIndexesAsync'te kurulur.
            filters.Add(Builders<SearchItemDocument>.Filter.Text(q));
        }

        var filter = Builders<SearchItemDocument>.Filter.And(filters);
        var totalCount = await db.Items.CountDocumentsAsync(
            filter,
            cancellationToken: cancellationToken);

        // int taşmasına karşı long: page = int.MaxValue olsa da skip hesaplanabilir.
        var skip = ((long)page - 1) * pageSize;
        if (skip >= totalCount)
        {
            return new ItemSearchResult([], totalCount);
        }

        var items = await db.Items
            .Find(filter)
            .Sort(Builders<SearchItemDocument>.Sort
                .Descending(item => item.UpdatedAt)
                // Eşit updatedAt'te sayfalama kaymasın diye deterministik ikincil sıra.
                .Ascending(item => item.Id))
            .Skip((int)skip)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

        return new ItemSearchResult(items, totalCount);
    }

    /// <summary>Detay: pazar koşulu sorgunun parçasıdır; başka pazarın ürünü "yok" sayılır.</summary>
    public async Task<SearchItemDocument?> GetAsync(
        string market,
        Guid id,
        CancellationToken cancellationToken)
    {
        var filter = Builders<SearchItemDocument>.Filter.Eq(item => item.Id, id)
            & Builders<SearchItemDocument>.Filter.Eq(item => item.MarketId, market);

        return await db.Items.Find(filter).FirstOrDefaultAsync(cancellationToken);
    }
}

/// <summary>Sayfa sonucu: <c>totalCount</c> filtrenin tamamını sayar.</summary>
public sealed record ItemSearchResult(
    IReadOnlyList<SearchItemDocument> Items,
    long TotalCount);
