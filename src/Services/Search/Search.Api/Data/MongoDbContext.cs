using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using Search.Api.Configuration;

namespace Search.Api.Data;

/// <summary>
/// D-P4-4/D-P4-5: MongoDB erişimi. Koleksiyonlar <c>items</c> ve <c>inbox</c>; bağlantı dizesi
/// <c>ConnectionStrings:Search</c>, veritabanı adı dizede yoksa <c>Search:DatabaseName</c>.
/// </summary>
public sealed class MongoDbContext
{
    public const string ItemsCollectionName = "items";
    public const string InboxCollectionName = "inbox";

    private readonly IMongoDatabase _database;

    static MongoDbContext()
    {
        // Driver 3 varsayılanı Unspecified: Guid alanları (itemId/vendorId/eventId) BSON'a
        // yazılabilmesi için temsil açıkça Standard (binary subtype 4) olmalı.
        BsonSerializer.TryRegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));

        // INC-41: DateTimeOffset varsayılan olarak {DateTime, Ticks, Offset} alt belgesi yazıyordu.
        // Sıralama/aralık sorguları ve dış araçlar için tarih **BSON date** (UTC) olmalı.
        BsonSerializer.TryRegisterSerializer(new DateTimeOffsetSerializer(BsonType.DateTime));
    }

    public MongoDbContext(IConfiguration configuration, IOptions<SearchOptions> options)
    {
        var connectionString = configuration.GetConnectionString("Search")
            ?? throw new InvalidOperationException("ConnectionStrings:Search tanımlı değil.");

        var url = new MongoUrl(connectionString);
        var databaseName = string.IsNullOrWhiteSpace(url.DatabaseName)
            ? options.Value.DatabaseName
            : url.DatabaseName;

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException("Search veritabanı adı tanımlı değil.");
        }

        var client = new MongoClient(url);
        _database = client.GetDatabase(databaseName);

        Items = _database.GetCollection<SearchItemDocument>(ItemsCollectionName);
        Inbox = _database.GetCollection<InboxDocument>(InboxCollectionName);
    }

    public IMongoCollection<SearchItemDocument> Items { get; }

    public IMongoCollection<InboxDocument> Inbox { get; }

    /// <summary>D-P4-4: metin indeksi + pazar/sıra indeksleri. Tekrar çalıştırmak zararsızdır.</summary>
    public async Task EnsureIndexesAsync(CancellationToken cancellationToken)
    {
        var itemIndexes = new[]
        {
            new CreateIndexModel<SearchItemDocument>(
                Builders<SearchItemDocument>.IndexKeys.Ascending(item => item.MarketId),
                new CreateIndexOptions { Name = "ix_items_market" }),
            new CreateIndexModel<SearchItemDocument>(
                Builders<SearchItemDocument>.IndexKeys
                    .Ascending(item => item.MarketId)
                    .Descending(item => item.UpdatedAt),
                new CreateIndexOptions { Name = "ix_items_market_updated" }),
            new CreateIndexModel<SearchItemDocument>(
                Builders<SearchItemDocument>.IndexKeys.Text(item => item.Title),
                new CreateIndexOptions { Name = "ix_items_title_text" }),
        };

        await Items.Indexes.CreateManyAsync(itemIndexes, cancellationToken);
    }
}
