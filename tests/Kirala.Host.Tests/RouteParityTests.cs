using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kirala.Host.Tests;

/// <summary>
/// K1 endpoint paritesi: dış yollar **birebir** aynı kalmalı (brief kapısı #3).
/// Beklenen tablo, taşınmadan önceki <c>Catalog.Api/Program.cs</c> + <c>Search.Api/Program.cs</c>
/// <c>Map*</c> çağrılarının listesidir; K2+ dilimlerinde yeni uç eklenirse bu tablo bilinçli güncellenir.
/// <para>
/// Test host'u tüm modüllerle açılır (kapı yok): gerçek kompozisyonun route tablosu doğrulanır.
/// Altyapı (Postgres/Mongo/Rabbit) gerekmez: arka plan tüketicisi kapalı, backfill kapalı,
/// DbContext/mongo istemcisi tembel; index kurulumu hata loglayıp devam eder (D-P4-4).
/// </para>
/// </summary>
public sealed class RouteParityTests : IClassFixture<RouteParityTests.ParityFactory>
{
    /// <summary>Taşınan yüzeyin tamamı: (metot, route pattern). Sıra bağımsız karşılaştırılır.</summary>
    private static readonly (string Method, string Pattern)[] ExpectedRoutes =
    [
        ("DELETE", "/api/vendor/items/{id}"),
        ("GET", "/api/items"),
        ("GET", "/api/items/{id}"),
        ("GET", "/api/search/items"),
        ("GET", "/api/search/items/{id}"),
        ("GET", "/api/vendor/items"),
        ("GET", "/health"),
        ("GET", "/health/ready"),
        ("POST", "/api/search/admin/replay-dlq"),
        ("POST", "/api/vendor/items"),
        ("PUT", "/api/vendor/items/{id}"),
    ];

    private readonly ParityFactory _factory;

    public RouteParityTests(ParityFactory factory) => _factory = factory;

    [Fact]
    public void Host_RouteTablosu_TasinanYuzeyle_BirebirAyni()
    {
        var actual = ReadRoutes(_factory)
            .OrderBy(route => route.Pattern, StringComparer.Ordinal)
            .ThenBy(route => route.Method, StringComparer.Ordinal)
            .ToArray();

        var expected = ExpectedRoutes
            .Select(route => route)
            .OrderBy(route => route.Pattern, StringComparer.Ordinal)
            .ThenBy(route => route.Method, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    private static (string Method, string Pattern)[] ReadRoutes(WebApplicationFactory<Program> factory)
    {
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        return dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => Methods(endpoint)
                .Select(method => (Method: method, Pattern: Normalize(endpoint.RoutePattern.RawText))))
            .ToArray();
    }

    /// <summary>
    /// Grup kökü (<c>MapGroup("/api/vendor/items")</c> + <c>MapGet("")</c>) ham desende sondaki "/"
    /// ile görünür; eşleşmede iki biçim aynıdır. Tablo dış yüzeyi (URL) yazsın diye normalize edilir.
    /// </summary>
    private static string Normalize(string? rawText)
    {
        var pattern = rawText ?? string.Empty;
        return pattern.Length > 1 ? pattern.TrimEnd('/') : pattern;
    }

    private static string[] Methods(RouteEndpoint endpoint)
    {
        var metadata = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>();
        return metadata?.HttpMethods.ToArray() ?? ["*"];
    }

    /// <summary>
    /// Altyapısız host: tüketici/backfill kapalı, Mongo hızlı hata verecek şekilde sahte adres.
    /// (Index kurulumu arka planda loglanır; test route tablosuna bakar.)
    /// </summary>
    public sealed class ParityFactory : WebApplicationFactory<Program>
    {
        public ParityFactory()
        {
            // Kapı yok: üretim varsayılanı tüm modüller. Kapı sessizce daralırsa test kırmızı olur.
            using var client = CreateClient();
            using var response = client.GetAsync("/health/ready").GetAwaiter().GetResult();
            response.EnsureSuccessStatusCode();

            using var payload = JsonDocument.Parse(
                response.Content.ReadAsStringAsync().GetAwaiter().GetResult());

            var modules = payload.RootElement
                .GetProperty("modules")
                .EnumerateArray()
                .Select(element => element.GetString() ?? string.Empty)
                .ToArray();

            Assert.Equal(["Catalog", "Search"], modules);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Search"] = "mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=500",
                    ["Search:ConsumerEnabled"] = "false",
                    ["Search:BackfillOnStartup"] = "false",
                    ["Outbox:Enabled"] = "false",
                    ["CatalogSeed:Enabled"] = "false",
                }));
        }
    }
}
