using Kirala.Host.Health;
using Kirala.Host.Modules;

var builder = WebApplication.CreateBuilder(args);

// K0: modul yok. K1'den itibaren her modul kendi Add* uzantisini buradan baglar.
builder.Services.AddKiralaModules(builder.Configuration);

var app = builder.Build();

app.MapHealthEndpoints();
app.MapKiralaModules();

app.Run();

// WebApplicationFactory<Program> icin gorunur olmali.
public partial class Program;
