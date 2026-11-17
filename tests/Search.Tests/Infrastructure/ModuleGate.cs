using System.Text.Json;

namespace Search.Tests.Infrastructure;

/// <summary>
/// K1 modül kapısı kanıtı: test host'u <c>/health/ready</c> yanıtında **yalnız** beklenen modülleri
/// döndürmeli. Kapı tutmazsa (ör. Catalog da açık kalırsa) test kırmızı olur; aksi halde Search
/// testleri farkında olmadan Postgres'e bağlanıp "geçen ama yanlış" yeşil üretebilirdi.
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
