using Microsoft.EntityFrameworkCore;
using Payment.Api.Data;
using Payment.Api.Outbox;
using Payment.Api.Payments;
using Kirala.Messaging.Outbox;
using PaymentOutboxMetrics = Payment.Api.Outbox.OutboxMetrics;
using SharedOutboxMetrics = Kirala.Messaging.Outbox.OutboxMetrics;
using Payment.Api.Providers;

var builder = WebApplication.CreateBuilder(args);

// Bağlantı dizesi ilk istekte okunur; böylece testler host'u kendi veritabanına yönlendirebilir.
builder.Services.AddDbContext<PaymentDbContext>((services, options) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var connectionString = configuration.GetConnectionString("Payment")
        ?? throw new InvalidOperationException("ConnectionStrings:Payment tanımlı değil.");

    options.UseNpgsql(connectionString);
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<PaymentService>();

// D-P5-7: Payment kendi outbox yayıncısını taşır (P3b deseninin kopyası).
// Outbox:Enabled=false iken arka plan döngüsü çalışmaz; test host'ları bunu kullanır.
builder.Services.AddMetrics();
builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection(OutboxOptions.SectionName));
builder.Services.PostConfigure<OutboxOptions>(options =>
{
    options.ConnectionName = "payment-outbox";
    // D-P5-7 davranışı: başarısız turdan sonra 1 sn bekle (Booking poll aralığını kullanır).
    options.FailureBackoffSeconds = 1;
});
builder.Services.AddSingleton<PaymentOutboxMetrics>();
builder.Services.AddSingleton<SharedOutboxMetrics>(services => services.GetRequiredService<PaymentOutboxMetrics>());
builder.Services.AddSingleton<IOutboxTransport, RabbitMqOutboxTransport>();
builder.Services.AddScoped<IOutboxSource, PaymentOutboxSource>();
builder.Services.AddHostedService<OutboxDispatcher>();

// D-P5-1: mod host kurulurken (Build sonrası, ilk istekten önce) doğrulanır.
builder.Services.AddSingleton<IPaymentProvider>(services => PaymentProviderFactory.Create(
    services.GetRequiredService<IConfiguration>(),
    services.GetRequiredService<IHostEnvironment>()));

var app = builder.Build();

// Validation must run before the server starts; invalid mode fails startup, not the first request.
app.Services.GetRequiredService<IPaymentProvider>();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.Migrate();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapPaymentEndpoints();

app.Run();

public partial class Program { }
