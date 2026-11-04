using Availability.Api.Availability;
using Availability.Api.Data;
using Availability.Api.Grpc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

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

// AC-10: deadline kontrolü yalnız bu servisin çağrılarına uygulanır.
builder.Services.AddSingleton<DeadlineInterceptor>();
builder.Services
    .AddGrpc()
    .AddServiceOptions<AvailabilityGrpcService>(options =>
        options.Interceptors.Add<DeadlineInterceptor>());

var app = builder.Build();

// Geliştirme kolaylığı: konteynerde şema boş gelirse uygulama ayağa kalksın (varsayılan kapalı).
if (app.Configuration.GetValue<bool>("MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>().Database.Migrate();
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapGrpcService<AvailabilityGrpcService>();

app.Run();

public partial class Program { }
