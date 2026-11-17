using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kirala.Host.Tests;

/// <summary>
/// Endpoint paritesi: dış yollar **birebir** aynı kalmalı (brief kapısı).
/// Beklenen tablo, K1-K3'te taşınan yüzeyin listesidir; K4'te yeni uç eklenirse bilinçli güncellenir.
/// <para>
/// K3: gRPC yüzeyi kaldırıldı; ayrı gRPC endpoint'i **yoktur** (ayrı test). Test host'u tüm modüllerle
/// açılır: gerçek kompozisyonun route tablosu doğrulanır.
/// Altyapı (Postgres/Mongo/Rabbit) gerekmez: tüketici/backfill/reaper kapalı, DbContext tembel.
/// </para>
/// </summary>
public sealed class RouteParityTests : IClassFixture<RouteParityTests.ParityFactory>
{
    /// <summary>Taşınan yüzeyin tamamı: (metot, route pattern). Sıra bağımsız karşılaştırılır.</summary>
    private static readonly (string Method, string Pattern)[] ExpectedRoutes =
    [
        ("DELETE", "/api/vendor/items/{id}"),
        ("GET", "/api/bookings"),
        ("GET", "/api/bookings/{id}"),
        ("GET", "/api/items"),
        ("GET", "/api/items/{id}"),
        ("GET", "/api/search/items"),
        ("GET", "/api/search/items/{id}"),
        ("GET", "/api/vendor/items"),
        ("GET", "/health"),
        ("GET", "/health/ready"),
        ("POST", "/api/bookings"),
        ("POST", "/api/bookings/{id}/cancel"),
        ("POST", "/api/search/admin/replay-dlq"),
        ("GET", "/api/payments/{id}"),
        ("GET", "/api/settlement/bookings/{bookingId:guid}"),
        ("GET", "/api/settlement/me/ledger"),
        ("GET", "/api/settlement/me/summary"),
        ("GET", "/api/settlement/payouts"),
        ("GET", "/api/settlement/sellers/{vendorId:guid}/ledger"),
        ("GET", "/api/settlement/sellers/{vendorId:guid}/summary"),
        ("POST", "/api/payments/authorize"),
        ("POST", "/api/payments/{id}/capture"),
        ("POST", "/api/payments/{id}/refund"),
        ("POST", "/api/payments/{id}/void"),
        ("POST", "/api/settlement/me/payouts"),
        ("POST", "/api/settlement/payouts/{id:guid}/paid"),
        ("POST", "/api/settlement/payouts/{id:guid}/rejected"),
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
            .OrderBy(route => route.Pattern, StringComparer.Ordinal)
            .ThenBy(route => route.Method, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// K3 kanıtı: süreç içi geçiş sonrası hiç gRPC endpoint'i kalmamalı; ayrı gRPC portu (8081) yok.
    /// </summary>
    [Fact]
    public void Host_GrpcYuzeyi_Yok()
    {
        var dataSource = _factory.Services.GetRequiredService<EndpointDataSource>();

        var grpcEndpoints = dataSource.Endpoints
            .Where(endpoint => endpoint.DisplayName?.StartsWith("gRPC - ", StringComparison.Ordinal) == true)
            .ToArray();

        Assert.Empty(grpcEndpoints);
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
    /// Altyapısız host: tüketici/backfill/reaper kapalı, Mongo hızlı hata verecek şekilde sahte adres.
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

            Assert.Equal(["Catalog", "Search", "Availability", "Booking", "Payment", "Settlement"], modules);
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
                    ["Reaper:Enabled"] = "false",
                    ["Refunds:Reaper:Enabled"] = "false",
                    ["Settlement:ConsumerEnabled"] = "false",
                    ["Payments:Mode"] = "inprocess",
                    ["Payments:TimeoutSeconds"] = "5",
                    // K4: Booking inprocess Map doğrulaması Payment DbContext'ini çözebilmeli.
                    ["ConnectionStrings:Payment"] = "Host=127.0.0.1;Port=1;Database=payment;Username=p;Password=p;Timeout=1",
                    ["ConnectionStrings:Settlement"] = "Host=127.0.0.1;Port=1;Database=settlement;Username=s;Password=s;Timeout=1",
                }));
        }
    }
}
