using System.Text.Json;

namespace Settlement.Tests.Infrastructure;

/// <summary>
/// K4 modül kapısı kanıtı: test host'u <c>/health/ready</c> yanıtında **yalnız** beklenen modülleri
/// döndürmeli. Kapı tutmazsa test kırmızı olur ("geçen ama yanlış" yeşil imkânsız).
/// </summary>
public static class ModuleGate
{
    public static void AssertLoaded(HttpClient client, params string[] expected)
    {
        using var response = client.GetAsync("/health/ready").GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();

        using var payload = JsonDocument.Parse(
            response.Content.ReadAsStringAsync().GetAwaiter().GetResult());

        var modules = payload.RootElement
            .GetProperty("modules")
            .EnumerateArray()
            .Select(element => element.GetString() ?? string.Empty)
            .ToArray();

        Assert.Equal(expected, modules);
    }
}
