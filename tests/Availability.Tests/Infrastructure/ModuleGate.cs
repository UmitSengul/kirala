using System.Text.Json;

namespace Availability.Tests.Infrastructure;

/// <summary>
/// K2 modül kapısı kanıtı: test host'u <c>/health/ready</c> yanıtında **yalnız** beklenen modülleri
/// döndürmeli. Kapı tutmazsa (ör. Catalog/Search de açık kalırsa) test kırmızı olur; aksi halde
/// Availability testleri farkında olmadan Catalog/Search altyapısına bağlanabilirdi.
/// </summary>
public static class ModuleGate
{
    /// <summary>Host'u başlatır ve etkin modül kümesini doğrular. Uyuşmazlıkta <see cref="Xunit.Sdk.XunitException"/>.</summary>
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
