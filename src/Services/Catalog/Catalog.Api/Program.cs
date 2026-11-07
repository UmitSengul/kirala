using System.Diagnostics.Metrics;
using Catalog.Api.Data;
using Catalog.Api.Items;
using Catalog.Api.Outbox;
using Kirala.Auth;
using Kirala.Messaging.Outbox;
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

builder.Services.AddSingleton(TimeProvider.System);

// P20-A (D-P25-2): yalnız /api/vendor/* korunur; public GET'ler anonim kalır. Audience Booking
// ve web BFF ile aynıdır (kirala-api); vendor rolü paylaşılan Kirala.Auth'tan gelir.
builder.Services.AddKiralaAuth(policies => policies.AddPolicy(
    AuthPolicies.Vendor,
    policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => AuthClaims.HasRole(context.User, AuthRoles.Vendor))));

// D-P4-1: paylaşılan yayıncı. Catalog kendi outbox'ını kendi EF sorgusuyla okur.
// Outbox:Enabled=false iken arka plan döngüsü çalışmaz; test host'ları bunu kullanır.
builder.Services.AddMetrics();
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
builder.Services.PostConfigure<OutboxOptions>(options => options.ConnectionName = "catalog-outbox");
builder.Services.AddSingleton(services => new Kirala.Messaging.Outbox.OutboxMetrics(
    services.GetRequiredService<IMeterFactory>(),
    services.GetRequiredService<IServiceScopeFactory>(),
    services.GetRequiredService<TimeProvider>(),
    "Kirala.Catalog"));
builder.Services.AddSingleton<IOutboxTransport, RabbitMqOutboxTransport>();
builder.Services.AddScoped<IOutboxSource, CatalogOutboxSource>();

// D-P4-3: seed ürün + item.upserted olaylarını aynı transaction'da yazar (CatalogSeed:Enabled).
builder.Services.AddHostedService<CatalogSeederService>();
builder.Services.AddHostedService<OutboxDispatcher>();

var app = builder.Build();

// P6-A deseni: eksik issuer/audience ve üretimde test imza anahtarı host'u durdurur.
AuthSetup.ValidateConfiguration(app.Configuration, app.Environment);

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.Migrate();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapItemsEndpoints();
app.MapVendorItemsEndpoints();

app.Run();

public partial class Program { }
