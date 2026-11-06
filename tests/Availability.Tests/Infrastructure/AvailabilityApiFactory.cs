using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Availability.Tests.Infrastructure;

/// <summary>
/// API host'unu test veritabanına yönlendirir; gRPC çağrıları TestServer üzerinden gerçek kanalla
/// yapılır. P6-C2: issuer/audience her ortamda verilir; test imza anahtarı <b>yalnız</b>
/// Development/Testing'de eklenir (üretimde <c>AuthOptions.Read</c> host'u durdurur).
/// </summary>
public sealed class AvailabilityApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Availability"] = connectionString,
                ["Auth:Issuer"] = TestServiceTokens.Issuer,
                ["Auth:Audience"] = TestServiceTokens.Audience,
                ["Auth:TestSigningKeyPem"] = TestServiceTokens.PublicKeyPem,
            }));
    }
}
