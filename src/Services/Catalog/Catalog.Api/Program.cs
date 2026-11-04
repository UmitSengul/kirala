using Catalog.Api.Data;
using Catalog.Api.Items;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Bağlantı dizesi ilk istekte okunur; böylece testler host'u kendi veritabanına yönlendirebilir.
builder.Services.AddDbContext<CatalogDbContext>((services, options) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var connectionString = configuration.GetConnectionString("Catalog")
        ?? throw new InvalidOperationException("ConnectionStrings:Catalog tanımlı değil.");

    options.UseNpgsql(connectionString);
});

var app = builder.Build();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.Migrate();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapItemsEndpoints();

app.Run();

public partial class Program { }
