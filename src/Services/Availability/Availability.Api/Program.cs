using Availability.Api.Availability;
using Availability.Api.Data;
using Availability.Api.Grpc;
using Kirala.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography.X509Certificates;

var builder = WebApplication.CreateBuilder(args);

// P13 (D-P13-2/4): iç hatlarda mTLS yalnız `Mtls:Enabled=true` iken etkin. Bayrak yoksa (test
// host'ları, laptop dev) hiçbir Kestrel ayarı değişmez: davranış bugünküyle birebir aynıdır.
// Yalnız HTTPS endpoint'leri etkilenir; Availability HTTP 8080 (/health) istemci sertifikası istemez.
ILoggerFactory? mtlsLoggerFactory = null;
if (builder.Configuration.GetValue<bool>("Mtls:Enabled"))
{
    var mtlsCaPath = builder.Configuration["Mtls:CaPath"] ?? "/certs/ca.crt";

    // CA ilk el sıkışmada bir kez yüklenir. Dosya yok/bozuk/yanlışsa `null` kalır; callback her
    // istemciyi reddeder (fail-closed), startup çökmez. Log'da yalnız CA yolu/olay adı bulunur.
    var mtlsRoots = new Lazy<X509Certificate2Collection?>(() =>
        DevCaTrust.LoadRootCa(
            mtlsCaPath,
            mtlsLoggerFactory?.CreateLogger("Kirala.Auth.MtlsServer")));

    builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https =>
    {
        https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
        https.ClientCertificateValidation = (certificate, _, errors) =>
            MtlsServer.ValidateClientCertificate(
                mtlsRoots.Value,
                certificate,
                errors,
                mtlsCaPath,
                mtlsLoggerFactory?.CreateLogger("Kirala.Auth.MtlsServer"));
    }));
}

// Bağlantı dizesi ilk istekte okunur; böylece testler host'u kendi veritabanına yönlendirebilir.
builder.Services.AddDbContext<AvailabilityDbContext>((services, options) =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var connectionString = configuration.GetConnectionString("Availability")
        ?? throw new InvalidOperationException("ConnectionStrings:Availability tanımlı değil.");

    options.UseNpgsql(connectionString);
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<HoldService>();

// P6-C2 (D-P6C-13): gRPC yüzeyi servis kimliği ister. /health anonimdir (AC-29); iş uçları
// aud=availability-api + realm_access.roles içinde service ister (AC-29/30/31/32).
var availabilityAudience = builder.Configuration["Auth:Audience"] ?? "availability-api";

builder.Services.AddKiralaAuth(policies => policies.AddPolicy(
    AuthPolicies.Service,
    policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context =>
            AuthClaims.HasRole(context.User, AuthRoles.Service)
            && AuthClaims.HasAudience(context.User, availabilityAudience))));

// AC-31: imzası/issuer'ı geçerli ama audience'ı kirala-api olan kullanıcı token'ı gRPC'de
// Unauthenticated değil PermissionDenied almalı. Audience doğrulaması token katmanından politikaya
// taşınır (P6-C1 deseni); süre/imza hataları yine Unauthenticated'dır (AC-32).
builder.Services.PostConfigure<JwtBearerOptions>(
    JwtBearerDefaults.AuthenticationScheme,
    options =>
    {
        options.Audience = null;
        options.TokenValidationParameters.ValidateAudience = false;
        options.TokenValidationParameters.ValidAudience = null;
        options.TokenValidationParameters.ValidAudiences = null;
    });

// AC-10: deadline kontrolü yalnız bu servisin çağrılarına uygulanır.
builder.Services.AddSingleton<DeadlineInterceptor>();
builder.Services
    .AddGrpc()
    .AddServiceOptions<AvailabilityGrpcService>(options =>
        options.Interceptors.Add<DeadlineInterceptor>());

var app = builder.Build();

// mTLS callback'leri ilk el sıkışmada çalışır; logger factory host kurulduktan sonra atanır.
mtlsLoggerFactory = app.Services.GetRequiredService<ILoggerFactory>();

// P6-C2: issuer/audience zorunlu; test imza anahtarı üretimde host'u durdurur.
AuthSetup.ValidateConfiguration(app.Configuration, app.Environment);

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>().Database.Migrate();
}

// Sıra: kimlik doğrulama → yetkilendirme → (gRPC endpoint'inde) deadline davranışı.
// /health bilerek anonimdir: compose healthcheck ve probe'lar tokensız çalışır.
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGrpcService<AvailabilityGrpcService>().RequireAuthorization(AuthPolicies.Service);

app.Run();

public partial class Program { }
