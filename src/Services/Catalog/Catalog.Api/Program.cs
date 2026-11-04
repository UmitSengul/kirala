using Catalog.Api.Items;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapItemsEndpoints();

app.Run();

public partial class Program { }
