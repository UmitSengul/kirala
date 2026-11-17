using Kirala.Auth;
using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Settlement.Api.Configuration;
using Settlement.Api.Data;
using Settlement.Api.Endpoints;
using Settlement.Api.Events;
using Settlement.Api.Ledger;
using Settlement.Api.Metrics;
using Settlement.Api.Payouts;

var builder = WebApplication.CreateBuilder(args);

// Bağlantı dizesi ilk istekte okunur; böylece testler host'u kendi veritabanına yönlendirebilir.
builder.Services.AddDbContext<SettlementDbContext>((services, options) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var connectionString = configuration.GetConnectionString("Settlement")
        ?? throw new InvalidOperationException("ConnectionStrings:Settlement tanımlı değil.");

    options.UseNpgsql(connectionString);
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<SettlementOptions>(
    builder.Configuration.GetSection(SettlementOptions.SectionName));

// AC-9: sayaçlar + DLQ gözlemcisi (paylaşılan host metrik isimlerini bilmez).
builder.Services.AddMetrics();
builder.Services.AddSingleton<SettlementMetrics>();
builder.Services.AddSingleton<IConsumerObserver>(services =>
    services.GetRequiredService<SettlementMetrics>());

// D-P26-6/7: her mesaj kendi DI scope'unda işlenir; DbContext scoped kalır.
builder.Services.AddScoped<SaleLedger>();
builder.Services.AddScoped<RefundLedger>();
builder.Services.AddScoped<SettlementQueries>();
builder.Services.AddScoped<PayoutService>();
builder.Services.AddScoped<BookingConfirmedHandler>();
builder.Services.AddScoped<PaymentRefundedHandler>();
builder.Services.AddScoped<SettlementEventDispatcher>();
builder.Services.AddSingleton<IConsumerHandler, ScopedSettlementConsumer>();

// D-P26-7: tek kuyruk iki routing anahtarına bağlanır; kuyruk/DLQ adları servis tarafından verilir.
builder.Services.AddSingleton(services =>
{
    var options = services.GetRequiredService<IOptions<SettlementOptions>>().Value;

    return new RabbitMqConsumerOptions
    {
        Enabled = options.ConsumerEnabled,
        ExchangeName = options.ExchangeName,
        QueueName = options.QueueName,
        RoutingKeys = options.RoutingKeys,
        DeadLetterQueueName = options.DeadLetterQueueName,
        Prefetch = options.Prefetch,
        MaxAttempts = options.MaxAttempts,
        RetryDelayMilliseconds = options.RetryDelayMilliseconds,
        ConnectionName = "settlement-consumer",
    };
});
builder.Services.AddHostedService<RabbitMqConsumerHost>();

// D-P26-8: yalnız admin rolü. Audience (kirala-api) shared JWT doğrulamasında zorunludur.
// P20-C (D-P27-3): satıcı `/me/*` uçları ayrı `vendor` politikasıyla korunur; roller kesişmez.
builder.Services.AddKiralaAuth(policies =>
{
    policies.AddPolicy(
        AuthPolicies.Admin,
        policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => AuthClaims.HasRole(context.User, AuthRoles.Admin)));

    policies.AddPolicy(
        AuthPolicies.Vendor,
        policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => AuthClaims.HasRole(context.User, AuthRoles.Vendor)));
});

var app = builder.Build();

// P6-A deseni: eksik issuer/audience ve üretimde test imza anahtarı host'u durdurur.
AuthSetup.ValidateConfiguration(app.Configuration, app.Environment);

// AC-2: geçersiz komisyon oranı (0 ≤ r < 1 dışı) host'u durdurur; ilk istekte değil.
app.Services.GetRequiredService<IOptions<SettlementOptions>>().Value.Validate();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<SettlementDbContext>().Database.Migrate();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapSettlementEndpoints();

app.Run();

public partial class Program { }
