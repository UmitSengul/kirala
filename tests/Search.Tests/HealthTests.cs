using System.Net.Http.Json;
using Search.Tests.Infrastructure;

namespace Search.Tests;

public class HealthTests
{
    [Fact]
    public async Task Health_ReturnsOk()
    {
        await using var env = await SearchTestEnvironment.StartAsync(consumerEnabled: false);

        var response = await env.Client.GetAsync("/health");

        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("ok", payload.GetProperty("status").GetString());
    }
}
