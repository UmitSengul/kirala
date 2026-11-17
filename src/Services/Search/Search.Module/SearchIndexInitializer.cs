using Search.Api.Data;

namespace Search.Api;

/// <summary>D-P4-4: indeksleri açılışta kurar. Mongo erişilemezse servis ayakta kalır.</summary>
public sealed class SearchIndexInitializer(
    MongoDbContext db,
    ILogger<SearchIndexInitializer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await db.EnsureIndexesAsync(stoppingToken);
            logger.LogInformation("search.indexes.ready");
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Kapanış.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "search.indexes.failed");
        }
    }
}
