using Kirala.Host.Modules;

namespace Kirala.Host.Health;

/// <summary>
/// Edge ve orkestrasyon icin iki uç: /health (liveness), /health/ready (readiness).
/// Readiness etkin modul adlarini dondurur; boylece "hangi moduller yuklendi" tek bakista gorulur
/// ve testler modul kapisini (Modules:Enabled) bu yanittan dogrular.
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

        // Registry DI'dan gelir: her host kendi etkin modul listesini tasir (statik durum yok).
        app.MapGet("/health/ready", (ModuleRegistry registry) => Results.Ok(new
        {
            status = "ready",
            host = "kirala-api",
            modules = registry.Loaded
        }));

        return app;
    }
}
