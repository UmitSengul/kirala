using Microsoft.Extensions.Options;
using Search.Api.Configuration;

namespace Search.Api.Backfill;

/// <summary>
/// D-P4-7: açılışta backfill. Catalog erişilemezse hata loglanır, servis ayakta kalır; boş indeksle
/// devam edilir ve bir sonraki açılış ikinci fırsat olur.
/// </summary>
public sealed class BackfillHostedService(
    CatalogBackfillService backfill,
    IOptions<SearchOptions> options,
    ILogger<BackfillHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.BackfillOnStartup)
        {
            logger.LogInformation("search.backfill.disabled");
            return;
        }

        try
        {
            var count = await backfill.RunIfEmptyAsync(stoppingToken);
            logger.LogInformation("search.backfill.finished items={Count}", count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Kapanış.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "search.backfill.failed");
        }
    }
}
