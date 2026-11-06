using Kirala.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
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

// P6-C1 (D-P6C-3): servis kimliği. /health anonimdir (AC-19); beş iş ucu
// aud=payment-api + realm_access.roles icinde service ister (AC-20/21/22).
var paymentAudience = builder.Configuration["Auth:Audience"] ?? "payment-api";

builder.Services.AddKiralaAuth(policies => policies.AddPolicy(
    AuthPolicies.Service,
    policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            AuthClaims.HasRole(context.User, AuthRoles.Service)
            && AuthClaims.HasAudience(context.User, paymentAudience))));

// AC-22: imzası/issuer'ı geçerli ama audience'ı başka API olan kullanıcı token'ı 401 değil
// 403 almalı. Audience doğrulaması token katmanından politikaya taşınır; izolasyon (aud=payment-api)
// politikada aynen korunur. Süre/imza hataları yine 401 auth.invalid_token'dır (AC-23).
builder.Services.PostConfigure<JwtBearerOptions>(
    JwtBearerDefaults.AuthenticationScheme,
    options =>
    {
        options.Audience = null;
        options.TokenValidationParameters.ValidateAudience = false;
        options.TokenValidationParameters.ValidAudience = null;
        options.TokenValidationParameters.ValidAudiences = null;
    });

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

// P6-C1: issuer/audience zorunlu; test imza anahtarı üretimde host'u durdurur.
AuthSetup.ValidateConfiguration(app.Configuration, app.Environment);

// Validation must run before the server starts; invalid mode fails startup, not the first request.
app.Services.GetRequiredService<IPaymentProvider>();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.Migrate();
}

// Sıra: auth → simulation → idempotency → gövde → iş kuralı (D-P6C-9). /health bilerek anonim.
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapPaymentEndpoints();

app.Run();

public partial class Program { }
