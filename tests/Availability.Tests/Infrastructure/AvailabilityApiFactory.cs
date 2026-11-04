using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Availability.Tests.Infrastructure;

/// <summary>API host'unu test veritabanına yönlendirir; gRPC çağrıları TestServer üzerinden gerçek kanalla yapılır.</summary>
public sealed class AvailabilityApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Availability"] = connectionString,
            }));
    }
}
