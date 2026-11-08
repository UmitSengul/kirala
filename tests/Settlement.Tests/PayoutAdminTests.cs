using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kirala.Auth;
using Settlement.Api.Domain;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-5 (D-P27-6): admin kararı yalnız <c>requested</c> durumundan yapılır. <c>paid</c> bakiyeyi
/// kalıcı düşürür, <c>rejected</c> rezervi geri bırakır; karar <c>decided_at</c> + <c>decided_by</c>
/// taşır. İkinci karar 409 <c>payout.invalid_state</c>, bilinmeyen 404 <c>payout.not_found</c>.
/// </summary>
public class PayoutAdminTests : PayoutApiTestBase
{
    private static readonly DateTimeOffset Now = new(2026, 11, 8, 9, 30, 0, TimeSpan.Zero);

    protected override TimeProvider? Clock => new FixedTimeProvider(Now);

    [Fact]
    public async Task AC_5_admin_paid_200_available_kalici_duser()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        var payoutId = await CreatePayoutAsync(vendor, 30m, "EUR");

        var list = await GetAsync("/api/settlement/payouts", AdminToken());
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var listPayload = await list.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, listPayload.GetProperty("total").GetInt32());
        var item = Assert.Single(listPayload.GetProperty("items").EnumerateArray());
        Assert.Equal(payoutId, item.GetProperty("id").GetGuid());
        Assert.Equal("requested", item.GetProperty("status").GetString());

        var paid = await PostAsync(
            $"/api/settlement/payouts/{payoutId}/paid",
            AdminToken());
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        var payload = await paid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("paid", payload.GetProperty("status").GetString());
        Assert.Equal(AdminId, payload.GetProperty("decidedBy").GetGuid());
        Assert.Equal(Now, payload.GetProperty("decidedAt").GetDateTimeOffset());

        Assert.Equal(1, await PayoutCountAsync(PayoutStatuses.Paid));
        Assert.Equal(0, await PayoutCountAsync(PayoutStatuses.Requested));

        // Defter değişmez; rezerv kalıcı düşer.
        var summary = await SummaryAsync(vendor);
        Assert.Equal(85m, Currency(summary, "netEarnings"));
        Assert.Equal(55m, Currency(summary, "availableAmount"));
    }

    [Fact]
    public async Task AC_5_admin_rejected_200_available_geri_gelir_ve_not_saklanir()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        var payoutId = await CreatePayoutAsync(vendor, 30m, "EUR");

        var rejected = await PostAsync(
            $"/api/settlement/payouts/{payoutId}/rejected",
            AdminToken(),
            new { note = "hesap doğrulanmadı" });
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        var payload = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("rejected", payload.GetProperty("status").GetString());
        Assert.Equal("hesap doğrulanmadı", payload.GetProperty("note").GetString());
        Assert.Equal(Now, payload.GetProperty("decidedAt").GetDateTimeOffset());
        Assert.Equal(AdminId, payload.GetProperty("decidedBy").GetGuid());

        var summary = await SummaryAsync(vendor);
        Assert.Equal(85m, Currency(summary, "netEarnings"));
        // Rezerv geri bırakıldı: tam bakiye yeniden kullanılabilir.
        Assert.Equal(85m, Currency(summary, "availableAmount"));

        var again = await PostAsync(
            "/api/settlement/me/payouts",
            VendorToken(vendor),
            new { amount = 20m, currency = "EUR" },
            Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task AC_5_ikinci_karar_409_invalid_state()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        var payoutId = await CreatePayoutAsync(vendor, 30m, "EUR");

        var first = await PostAsync(
            $"/api/settlement/payouts/{payoutId}/rejected",
            AdminToken(),
            new { note = "test" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await PostAsync(
            $"/api/settlement/payouts/{payoutId}/rejected",
            AdminToken(),
            new { note = "tekrar" });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("payout.invalid_state", await ReadCodeAsync(second));

        // paid talebi rejected yapılamaz.
        var paidId = await CreatePayoutAsync(vendor, 10m, "EUR");
        var paid = await PostAsync(
            $"/api/settlement/payouts/{paidId}/paid",
            AdminToken());
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        var rejectPaid = await PostAsync(
            $"/api/settlement/payouts/{paidId}/rejected",
            AdminToken(),
            new { note = "olmaz" });
        Assert.Equal(HttpStatusCode.Conflict, rejectPaid.StatusCode);
        Assert.Equal("payout.invalid_state", await ReadCodeAsync(rejectPaid));

        var payTwice = await PostAsync(
            $"/api/settlement/payouts/{paidId}/paid",
            AdminToken());
        Assert.Equal(HttpStatusCode.Conflict, payTwice.StatusCode);
        Assert.Equal("payout.invalid_state", await ReadCodeAsync(payTwice));
    }

    [Fact]
    public async Task AC_5_bilinmeyen_talep_404_payout_not_found()
    {
        var unknown = Guid.NewGuid();

        var paid = await PostAsync(
            $"/api/settlement/payouts/{unknown}/paid",
            AdminToken());
        Assert.Equal(HttpStatusCode.NotFound, paid.StatusCode);
        Assert.Equal("payout.not_found", await ReadCodeAsync(paid));

        var rejected = await PostAsync(
            $"/api/settlement/payouts/{unknown}/rejected",
            AdminToken(),
            new { note = "yok" });
        Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        Assert.Equal("payout.not_found", await ReadCodeAsync(rejected));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("vendor")]
    [InlineData("service")]
    public async Task AC_5_admin_olmayan_403_auth_forbidden(string role)
    {
        var token = TestTokens.CreateWithRoles($"non-admin-{role}@kirala.test", role);

        var list = await GetAsync("/api/settlement/payouts", token);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal("auth.forbidden", await ReadCodeAsync(list));

        var paid = await PostAsync(
            $"/api/settlement/payouts/{Guid.NewGuid()}/paid",
            token);
        Assert.Equal(HttpStatusCode.Forbidden, paid.StatusCode);
    }

    [Fact]
    public async Task AC_5_tokensiz_401()
    {
        var response = await Client.GetAsync("/api/settlement/payouts");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("auth.unauthenticated", await ReadCodeAsync(response));
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("REQUESTED")]
    [InlineData("all")]
    public async Task AC_5_gecersiz_status_400_request_invalid(string status)
    {
        var response = await GetAsync(
            $"/api/settlement/payouts?status={status}",
            AdminToken());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("request.invalid", await ReadCodeAsync(response));
    }

    [Fact]
    public async Task AC_5_durum_filtresi_ve_varsayilan_requested()
    {
        var vendor = Guid.NewGuid();
        await SeedSaleAsync(vendor, 100m, "EUR");
        await SeedPayoutAsync(vendor, 5m, "EUR", PayoutStatuses.Paid, at: DateTimeOffset.UnixEpoch);
        await SeedPayoutAsync(vendor, 6m, "EUR", PayoutStatuses.Rejected, at: DateTimeOffset.UnixEpoch);
        var requestedId = await CreatePayoutAsync(vendor, 7m, "EUR");

        var requested = await GetAsync("/api/settlement/payouts", AdminToken());
        var requestedPayload = await requested.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, requestedPayload.GetProperty("total").GetInt32());
        Assert.Equal(
            requestedId,
            requestedPayload.GetProperty("items")[0].GetProperty("id").GetGuid());

        var paid = await GetAsync("/api/settlement/payouts?status=paid", AdminToken());
        var paidPayload = await paid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, paidPayload.GetProperty("total").GetInt32());
        Assert.Equal(
            "paid",
            paidPayload.GetProperty("items")[0].GetProperty("status").GetString());

        var rejected = await GetAsync("/api/settlement/payouts?status=rejected", AdminToken());
        var rejectedPayload = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, rejectedPayload.GetProperty("total").GetInt32());
    }

    private async Task<Guid> CreatePayoutAsync(Guid vendor, decimal amount, string currency)
    {
        var response = await PostAsync(
            "/api/settlement/me/payouts",
            VendorToken(vendor),
            new { amount, currency },
            Guid.NewGuid().ToString("N"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id")
            .GetGuid();
    }

    private async Task<int> PayoutCountAsync(string status)
    {
        var response = await GetAsync(
            $"/api/settlement/payouts?status={status}",
            AdminToken());
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        return payload.GetProperty("total").GetInt32();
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
