using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Settlement.Api.Domain;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-6 (D-P27-5): aynı satıcı+para birimi için paralel talepler tek transaction + advisory kilitle
/// serileşir; bakiye sınırında yalnız biri 201 olur, diğeri 409, bakiye negatife düşmez. Aynı
/// idempotency anahtarıyla paralel iki istek tek satır üretir (201 + 200).
/// </summary>
public class PayoutConcurrencyTests : PayoutApiTestBase
{
    private const string PayoutsPath = "/api/settlement/me/payouts";

    [Fact]
    public async Task AC_6_bakiye_sinirinda_paralel_iki_talep_tek_201_digeri_409()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");

        var responses = await Task.WhenAll(
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 85m, currency = "EUR" },
                Guid.NewGuid().ToString("N")),
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 85m, currency = "EUR" },
                Guid.NewGuid().ToString("N")));

        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));

        var conflict = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        var code = await ReadCodeAsync(conflict);
        Assert.Contains(
            code,
            new[] { "payout.already_requested", "payout.insufficient_balance" });

        await using var db = Database.CreateDbContext();
        Assert.Equal(
            1,
            await db.PayoutRequests.CountAsync(
                payout => payout.Status == PayoutStatuses.Requested));

        var summary = await SummaryAsync(vendor);
        Assert.Equal(0m, Currency(summary, "availableAmount"));
        Assert.True(Currency(summary, "availableAmount") >= 0m);
    }

    [Fact]
    public async Task AC_6_paralel_farkli_tutarlar_bakiye_negatif_olmaz()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");

        var responses = await Task.WhenAll(
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 50m, currency = "EUR" },
                Guid.NewGuid().ToString("N")),
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 50m, currency = "EUR" },
                Guid.NewGuid().ToString("N")));

        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));

        var summary = await SummaryAsync(vendor);
        Assert.Equal(35m, Currency(summary, "availableAmount"));

        await using var db = Database.CreateDbContext();
        Assert.Equal(
            1,
            await db.PayoutRequests.CountAsync(
                payout => payout.Status == PayoutStatuses.Requested));
    }

    [Fact]
    public async Task AC_6_ayni_anahtar_paralel_tek_satir_201_ve_200()
    {
        var vendor = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("N");
        await SeedSaleAsync(vendor, 100m, "EUR");

        var responses = await Task.WhenAll(
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 10m, currency = "EUR" },
                key),
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 10m, currency = "EUR" },
                key));

        var statuses = responses.Select(response => response.StatusCode).ToList();
        Assert.Contains(HttpStatusCode.Created, statuses);
        Assert.Contains(HttpStatusCode.OK, statuses);
        Assert.DoesNotContain(HttpStatusCode.Conflict, statuses);

        var ids = new List<Guid>();
        foreach (var response in responses)
        {
            var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
            ids.Add(payload.GetProperty("id").GetGuid());
        }

        Assert.Single(ids.Distinct());

        await using var db = Database.CreateDbContext();
        Assert.Equal(
            1,
            await db.PayoutRequests.CountAsync(payout => payout.IdempotencyKey == key));
    }

    [Fact]
    public async Task AC_6_paralel_talepler_sonrasi_bakiye_negatif_degil()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 10m, "EUR");

        // 8.50 available; iki paralel 5.00 talebi toplamı bakiyeyi aşar → yalnız biri rezerve edilir.
        var responses = await Task.WhenAll(
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 5m, currency = "EUR" },
                Guid.NewGuid().ToString("N")),
            PostAsync(
                PayoutsPath,
                VendorToken(vendor),
                new { amount = 5m, currency = "EUR" },
                Guid.NewGuid().ToString("N")));

        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));

        var summary = await SummaryAsync(vendor);
        Assert.True(Currency(summary, "availableAmount") >= 0m);
        Assert.Equal(3.50m, Currency(summary, "availableAmount"));
    }

    private async Task<JsonElement> SummaryAsync(Guid vendor)
    {
        var response = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static decimal Currency(JsonElement summary, string property)
        => summary
            .GetProperty("currencies")
            .EnumerateArray()
            .Single(item => item.GetProperty("currency").GetString() == "EUR")
            .GetProperty(property)
            .GetDecimal();
}
