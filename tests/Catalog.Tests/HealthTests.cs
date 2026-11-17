using Catalog.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Catalog.Tests;

public class HealthTests : IClassFixture<CatalogHealthFactory>
{
    private readonly HttpClient _client;

    public HealthTests(CatalogHealthFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await _client.GetAsync("/health");
        response.EnsureSuccessStatusCode();
    }
}
