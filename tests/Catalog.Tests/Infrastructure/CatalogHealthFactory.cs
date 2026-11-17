using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Catalog.Tests.Infrastructure;

/// <summary>
/// <c>/health</c> testi için veritabanı gerektirmeyen host: yalnız Catalog modülü açıktır.
/// (Health ucu DbContext çözmez; bu yüzden bağlantı dizesi verilmez.)
/// </summary>
public sealed class CatalogHealthFactory : WebApplicationFactory<Program>
{
    public CatalogHealthFactory()
    {
        using var client = CreateClient();
        ModuleGate.AssertLoaded(client, "Catalog");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("Modules:Enabled:0", "Catalog");
}
