using MongoDB.Driver;

namespace Search.Tests.Infrastructure;

/// <summary>
/// Her test için rastgele <c>search_test_&lt;12hex&gt;</c> veritabanı; test bitince drop.
/// <c>KIRALA_TEST_MONGO</c> yoksa sessiz skip yok: açık hata.
/// </summary>
public sealed class SearchMongoDatabase : IAsyncDisposable
{
    public const string EnvironmentVariable = "KIRALA_TEST_MONGO";

    private readonly MongoClient _client;

    private SearchMongoDatabase(MongoClient client, string databaseName, string connectionString)
    {
        _client = client;
        DatabaseName = databaseName;
        ConnectionString = connectionString;
    }

    public string DatabaseName { get; }

    public string ConnectionString { get; }

    public IMongoDatabase Database => _client.GetDatabase(DatabaseName);

    public static SearchMongoDatabase Start()
    {
        var baseUri = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(baseUri))
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariable} tanımlı değil; P4-B testleri gerçek MongoDB ister " +
                "(örn. mongodb://10.200.0.2:27017). Sessiz skip yasak.");
        }

        var databaseName = "search_test_" + Guid.NewGuid().ToString("N")[..12];
        var urlBuilder = new MongoUrlBuilder(baseUri) { DatabaseName = databaseName };
        var url = urlBuilder.ToMongoUrl();
        var client = new MongoClient(url);

        return new SearchMongoDatabase(client, databaseName, url.ToString());
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _client.DropDatabaseAsync(DatabaseName);
        }
        finally
        {
            _client.Dispose();
        }
    }
}
