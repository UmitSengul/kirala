using Kirala.Host.Modules;

namespace Kirala.Host.Health;

/// <summary>
/// Edge ve orkestrasyon icin iki uç: /health (liveness), /health/ready (readiness).
/// Readiness modul sayisini da dondurur; boylece "modul yuklendi mi" tek bakista gorulur.
/// </summary>
public static class HealthEndpoints
{
    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new
        {
            status = "ok",
            host = "kirala-api"
        }));

        app.MapGet("/health/ready", () => Results.Ok(new
        {
            status = "ready",
            host = "kirala-api",
            modules = ModuleRegistry.Loaded
        }));

        return app;
    }
}
