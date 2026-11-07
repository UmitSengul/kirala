using System.Net.Http.Json;
using System.Text.Json;
using Settlement.Api.Domain;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-2 (D-P27-2): <c>availableAmount = Σ vendor_amount − Σ payout(requested|paid)</c>, para birimi
/// başına. Satış artırır, iade azaltır; requested rezerve eder, paid kalıcı düşer, rejected geri bırakır.
/// </summary>
public class PayoutBalanceTests : PayoutApiTestBase
{
    [Fact]
    public async Task AC_2_available_defter_eksi_requested_ve_paid()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedSaleAsync(vendor, 50m, "USD", DateTimeOffset.UnixEpoch.AddHours(2));

        var baseline = await SummaryAsync(vendor);
        Assert.Equal(85m, Currency(baseline, "EUR", "availableAmount"));
        Assert.Equal(42.50m, Currency(baseline, "USD", "availableAmount"));

        // requested rezerve eder, paid kalıcı düşer, rejected toplama girmez.
        await SeedPayoutAsync(vendor, 30m, "EUR", PayoutStatuses.Requested);
        await SeedPayoutAsync(vendor, 10m, "USD", PayoutStatuses.Paid);
        await SeedPayoutAsync(vendor, 20m, "EUR", PayoutStatuses.Rejected);

        var after = await SummaryAsync(vendor);
        Assert.Equal(55m, Currency(after, "EUR", "availableAmount"));
        Assert.Equal(32.50m, Currency(after, "USD", "availableAmount"));
        // Defter değişmez: netEarnings payout'lardan etkilenmez.
        Assert.Equal(85m, Currency(after, "EUR", "netEarnings"));
    }

    [Fact]
    public async Task AC_2_iade_negative_etki_ve_rezerv()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedRefundAsync(vendor, 40m, "EUR");
        await SeedPayoutAsync(vendor, 40m, "EUR", PayoutStatuses.Requested);

        var summary = await SummaryAsync(vendor);

        Assert.Equal(100m, Currency(summary, "EUR", "grossSales"));
        Assert.Equal(40m, Currency(summary, "EUR", "refunds"));
        Assert.Equal(51m, Currency(summary, "EUR", "netEarnings"));
        Assert.Equal(11m, Currency(summary, "EUR", "availableAmount"));
    }

    [Theory]
    [InlineData(PayoutStatuses.Requested)]
    [InlineData(PayoutStatuses.Paid)]
    public async Task AC_2_tam_bakiye_sifir_ve_negatif_olmaz(string status)
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 10m, "EUR");
        await SeedPayoutAsync(vendor, 8.50m, "EUR", status);

        var summary = await SummaryAsync(vendor);

        Assert.Equal(8.50m, Currency(summary, "EUR", "netEarnings"));
        Assert.Equal(0m, Currency(summary, "EUR", "availableAmount"));
    }

    [Fact]
    public async Task AC_2_para_birimleri_ayri_bakiyeler()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedSaleAsync(vendor, 50m, "USD", DateTimeOffset.UnixEpoch.AddHours(2));
        await SeedPayoutAsync(vendor, 85m, "EUR", PayoutStatuses.Requested);

        var summary = await SummaryAsync(vendor);

        Assert.Equal(0m, Currency(summary, "EUR", "availableAmount"));
        Assert.Equal(42.50m, Currency(summary, "USD", "availableAmount"));
        Assert.Equal(2, summary.GetProperty("currencies").GetArrayLength());
    }

    [Fact]
    public async Task AC_2_admin_ozeti_available_alani_tasir()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedPayoutAsync(vendor, 25m, "EUR", PayoutStatuses.Requested);

        var response = await GetAsync(
            $"/api/settlement/sellers/{vendor}/summary",
            AdminToken());
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(60m, Currency(payload, "EUR", "availableAmount"));
        Assert.Equal(85m, Currency(payload, "EUR", "netEarnings"));
    }

    private async Task<JsonElement> SummaryAsync(Guid vendor)
    {
        var response = await GetAsync("/api/settlement/me/summary", VendorToken(vendor));
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);

        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static decimal Currency(JsonElement summary, string currency, string property)
        => summary
            .GetProperty("currencies")
            .EnumerateArray()
            .Single(item => item.GetProperty("currency").GetString() == currency)
            .GetProperty(property)
            .GetDecimal();
}
