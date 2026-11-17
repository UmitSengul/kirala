using System.Net;
using Kirala.Auth;
using Kirala.Host.Health;
using Kirala.Host.Modules;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

const int HttpPort = 8080;
const int GrpcPort = 8081;

builder.WebHost.ConfigureKestrel(options =>
{
    // 8080: HTTP/1.1 + h2c. Edge/health'in yanı sıra h2c gRPC de bu porttan erişilebilir.
    options.ListenAnyIP(HttpPort, listen => listen.Protocols = HttpProtocols.Http1AndHttp2);

    // K2: eski Availability gRPC portu korunur; YALNIZ loopback (127.0.0.1) — ağdan erişilemez.
    // K3: 8081 kaldirilacak (Booking surec ici). O zaman gRPC yüzeyi yalnız 8080 h2c'de kalır.
    options.Listen(IPAddress.Loopback, GrpcPort, listen => listen.Protocols = HttpProtocols.Http2);
});

// Tek JWT doğrulaması: modüller AddKiralaAuth ÇAĞIRMAZ, yalnız politika ekler.
builder.Services.AddKiralaAuth();
builder.Services.AddKiralaModules(builder.Configuration);

// ValidAudiences tek yerden: registry'deki modül audience'ları + Auth:Audience (web BFF).
// ValidateAudience=true kalır; audience izolasyonu politika düzeyinde (HasAudience) sürer.
builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .PostConfigure<ModuleRegistry, IConfiguration>((options, modules, configuration) =>
    {
        var parameters = options.TokenValidationParameters;

        options.Audience = null;
        parameters.ValidAudience = null;
        parameters.ValidAudiences = modules.Audiences
            .Append(configuration["Auth:Audience"] ?? string.Empty)
            .Where(audience => !string.IsNullOrWhiteSpace(audience))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        parameters.ValidateAudience = true;
    });

var app = builder.Build();

var modules = app.Services.GetRequiredService<ModuleRegistry>();

// Tek JWT doğrulaması: auth kaydeden bir modül varsa doğrulama ve ara katman host seviyesindedir.
if (modules.UsesAuthentication)
{
    // P6-A deseni: eksik issuer/audience ve üretimde test imza anahtarı host'u durdurur.
    AuthSetup.ValidateConfiguration(app.Configuration, app.Environment);

    app.UseAuthentication();
    app.UseAuthorization();
}

app.MapHealthEndpoints();
app.MapKiralaModules();

app.Run();

// WebApplicationFactory<Program> icin gorunur olmali.
public partial class Program;
