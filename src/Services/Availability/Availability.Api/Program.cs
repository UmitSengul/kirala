using Availability.Api.Availability;
using Availability.Api.Data;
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

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

public partial class Program { }
