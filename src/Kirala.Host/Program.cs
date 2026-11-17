using Kirala.Auth;
using Kirala.Host.Health;
using Kirala.Host.Modules;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// K1: modül kompozisyonu. Etkin küme Modules:Enabled ile daraltılabilir (testler tek modül açar);
// anahtar yoksa tüm modüller etkindir (üretim varsayılanı).
builder.Services.AddKiralaModules(builder.Configuration);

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
