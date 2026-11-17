using Microsoft.Extensions.DependencyInjection;

namespace Catalog.Api.Data;

/// <summary>
/// D-P4-3: açılışta seed'i çalıştırır. Yalnız <c>CatalogSeed:Enabled=true</c> iken çalışır
/// (compose açar; test host'ları ve sağlık testi kapalı tutar) ve hata host'u düşürmez.
/// </summary>
public sealed class CatalogSeederService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<CatalogSeederService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("CatalogSeed:Enabled"))
        {
            logger.LogInformation("catalog.seed.disabled");
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

            var written = await CatalogSeed.SeedAsync(db, timeProvider, stoppingToken);
            logger.LogInformation("catalog.seed.completed events={Count}", written);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Kapanış: yarım kalan tur yok sayılır.
        }
        catch (Exception exception)
        {
            // Seed hatası host'u düşürmez; migration/DB sorunu ayrıca loglanır.
            logger.LogError(exception, "catalog.seed.failed");
        }
    }
}
