using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kirala.Auth;
using Microsoft.EntityFrameworkCore;
using Settlement.Api.Data;
using Settlement.Api.Domain;
using Settlement.Api.Ledger;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-8: yalnız admin sorguları. Summary para birimi başına toplamlar, ledger sayfalama
/// (1…200, page≥1), bilinmeyen satıcı boş özet, bilinmeyen booking 404, tokensız 401,
/// admin olmayan 403.
/// </summary>
public class SettlementApiTests : IAsyncLifetime
{
    private static readonly string AdminToken =
        TestTokens.CreateWithRoles("admin@kirala.test", AuthRoles.Admin);

    private static readonly string CustomerToken =
        TestTokens.CreateWithRoles("demo@kirala.test", AuthRoles.Customer);

    private SettlementDatabase _database = null!;

    private SettlementApiFactory _factory = null!;

    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _database = await SettlementDatabase.StartAsync();
        _factory = new SettlementApiFactory(_database.ConnectionString);
        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task AC_8_summary_para_birimi_basina_toplamlar()
    {
        var vendorId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(vendorId, bookingId, 45.00m, "EUR");
        await SeedRefundAsync(vendorId, bookingId, 45.00m, 6.75m, "EUR");
        await SeedSaleAsync(vendorId, Guid.NewGuid(), 10.00m, "USD");

        var response = await GetAsync(
            $"/api/settlement/sellers/{vendorId}/summary",
            AdminToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(vendorId, payload.GetProperty("vendorId").GetGuid());

        var currencies = payload.GetProperty("currencies").EnumerateArray().ToList();
        Assert.Equal(2, currencies.Count);

        var eur = currencies.Single(currency => currency.GetProperty("currency").GetString() == "EUR");
        Assert.Equal(45.00m, eur.GetProperty("grossSales").GetDecimal());
        Assert.Equal(45.00m, eur.GetProperty("refunds").GetDecimal());
        Assert.Equal(6.75m, eur.GetProperty("commission").GetDecimal());
        Assert.Equal(6.75m, eur.GetProperty("commissionReversed").GetDecimal());
        Assert.Equal(0.00m, eur.GetProperty("netEarnings").GetDecimal());

        var usd = currencies.Single(currency => currency.GetProperty("currency").GetString() == "USD");
        Assert.Equal(10.00m, usd.GetProperty("grossSales").GetDecimal());
        Assert.Equal(1.50m, usd.GetProperty("commission").GetDecimal());
        Assert.Equal(8.50m, usd.GetProperty("netEarnings").GetDecimal());
    }

    [Fact]
    public async Task AC_8_bilinmeyen_satici_bos_ozet()
    {
        var response = await GetAsync(
            $"/api/settlement/sellers/{Guid.NewGuid()}/summary",
            AdminToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(payload.GetProperty("currencies").EnumerateArray());
    }

    [Fact]
    public async Task AC_8_ledger_sayfalama_ve_currency_filtresi()
    {
        var vendorId = Guid.NewGuid();
        await SeedSaleAsync(vendorId, Guid.NewGuid(), 10.00m, "EUR", createdAt: DateTimeOffset.UnixEpoch.AddHours(1));
        await SeedSaleAsync(vendorId, Guid.NewGuid(), 20.00m, "EUR", createdAt: DateTimeOffset.UnixEpoch.AddHours(2));
        await SeedSaleAsync(vendorId, Guid.NewGuid(), 30.00m, "USD", createdAt: DateTimeOffset.UnixEpoch.AddHours(3));

        var defaultPage = await GetAsync(
            $"/api/settlement/sellers/{vendorId}/ledger",
            AdminToken);
        Assert.Equal(HttpStatusCode.OK, defaultPage.StatusCode);

        var defaultPayload = await defaultPage.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, defaultPayload.GetProperty("page").GetInt32());
        Assert.Equal(50, defaultPayload.GetProperty("pageSize").GetInt32());
        Assert.Equal(3, defaultPayload.GetProperty("total").GetInt32());
        Assert.Equal(3, defaultPayload.GetProperty("items").GetArrayLength());

        var secondPage = await GetAsync(
            $"/api/settlement/sellers/{vendorId}/ledger?page=2&pageSize=1",
            AdminToken);
        var secondPayload = await secondPage.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, secondPayload.GetProperty("total").GetInt32());
        Assert.Equal(1, secondPayload.GetProperty("items").GetArrayLength());

        var eurOnly = await GetAsync(
            $"/api/settlement/sellers/{vendorId}/ledger?currency=EUR",
            AdminToken);
        var eurPayload = await eurOnly.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, eurPayload.GetProperty("total").GetInt32());
        Assert.All(
            eurPayload.GetProperty("items").EnumerateArray(),
            item => Assert.Equal("EUR", item.GetProperty("currency").GetString()));
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=201")]
    public async Task AC_8_gecersiz_sayfalama_400_request_invalid(string query)
    {
        var vendorId = Guid.NewGuid();

        var response = await GetAsync(
            $"/api/settlement/sellers/{vendorId}/ledger?{query}",
            AdminToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("request.invalid", payload.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("page=1&pageSize=1")]
    [InlineData("page=1&pageSize=200")]
    [InlineData("page=2&pageSize=200")]
    [InlineData("page=2147483647&pageSize=200")]
    public async Task AC_8_sinir_sayfalama_200(string query)
    {
        var vendorId = Guid.NewGuid();

        var response = await GetAsync(
            $"/api/settlement/sellers/{vendorId}/ledger?{query}",
            AdminToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AC_8_bilinmeyen_booking_404()
    {
        var response = await GetAsync(
            $"/api/settlement/bookings/{Guid.NewGuid()}",
            AdminToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("booking.not_found", payload.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_8_booking_detay_ve_defter_satirlari()
    {
        var vendorId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(vendorId, bookingId, 45.00m, "EUR");
        await SeedRefundAsync(vendorId, bookingId, 45.00m, 6.75m, "EUR");

        var response = await GetAsync(
            $"/api/settlement/bookings/{bookingId}",
            AdminToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        var booking = payload.GetProperty("booking");
        Assert.Equal(bookingId, booking.GetProperty("bookingId").GetGuid());
        Assert.Equal(vendorId, booking.GetProperty("vendorId").GetGuid());
        Assert.Equal("EUR", booking.GetProperty("currency").GetString());
        Assert.Equal(45.00m, booking.GetProperty("gross").GetDecimal());
        Assert.Equal(0.15m, booking.GetProperty("commissionRate").GetDecimal());

        var entries = payload.GetProperty("entries").EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);

        var sale = entries.Single(entry => entry.GetProperty("kind").GetString() == LedgerKinds.Sale);
        Assert.Equal(45.00m, sale.GetProperty("gross").GetDecimal());
        Assert.Equal(6.75m, sale.GetProperty("commission").GetDecimal());
        Assert.Equal(38.25m, sale.GetProperty("vendorAmount").GetDecimal());

        var refund = entries.Single(entry => entry.GetProperty("kind").GetString() == LedgerKinds.Refund);
        Assert.Equal(-45.00m, refund.GetProperty("gross").GetDecimal());
        Assert.Equal(-6.75m, refund.GetProperty("commission").GetDecimal());
        Assert.Equal(-38.25m, refund.GetProperty("vendorAmount").GetDecimal());
    }

    [Fact]
    public async Task AC_8_tokensiz_401_auth_unauthenticated()
    {
        var response = await _client.GetAsync(
            $"/api/settlement/sellers/{Guid.NewGuid()}/summary");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.unauthenticated", payload.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("vendor")]
    [InlineData("service")]
    public async Task AC_8_admin_olmayan_403_auth_forbidden(string role)
    {
        var token = TestTokens.CreateWithRoles($"non-admin-{role}@kirala.test", role);

        var response = await GetAsync(
            $"/api/settlement/sellers/{Guid.NewGuid()}/summary",
            token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.forbidden", payload.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AC_8_admin_token_200()
    {
        var response = await GetAsync(
            $"/api/settlement/sellers/{Guid.NewGuid()}/ledger",
            AdminToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await _client.SendAsync(request);
    }

    private async Task SeedSaleAsync(
        Guid vendorId,
        Guid bookingId,
        decimal gross,
        string currency,
        DateTimeOffset? createdAt = null)
    {
        var now = createdAt ?? DateTimeOffset.UnixEpoch.AddHours(1);
        var commission = MoneyMath.Commission(gross, 0.15m);

        await using var db = _database.CreateDbContext();

        db.Bookings.Add(new BookingRecord
        {
            BookingId = bookingId,
            VendorId = vendorId,
            MarketId = "DE",
            ItemId = TestEventFactory.DefaultItemId,
            Currency = currency,
            Gross = gross,
            CommissionRate = 0.15m,
            ConfirmedAt = now,
            CreatedAt = now,
        });

        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            BookingId = bookingId,
            VendorId = vendorId,
            MarketId = "DE",
            Kind = LedgerKinds.Sale,
            Gross = gross,
            Commission = commission,
            VendorAmount = gross - commission,
            Currency = currency,
            CommissionRate = 0.15m,
            OccurredAt = now,
            SourceEventId = Guid.NewGuid(),
            CreatedAt = now,
        });

        await db.SaveChangesAsync();
    }

    private async Task SeedRefundAsync(
        Guid vendorId,
        Guid bookingId,
        decimal amount,
        decimal commissionReversed,
        string currency,
        DateTimeOffset? createdAt = null)
    {
        var now = createdAt ?? DateTimeOffset.UnixEpoch.AddHours(2);

        await using var db = _database.CreateDbContext();

        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            BookingId = bookingId,
            VendorId = vendorId,
            MarketId = "DE",
            Kind = LedgerKinds.Refund,
            Gross = -amount,
            Commission = -commissionReversed,
            VendorAmount = -(amount - commissionReversed),
            Currency = currency,
            CommissionRate = 0.15m,
            OccurredAt = now,
            SourceEventId = Guid.NewGuid(),
            CreatedAt = now,
        });

        await db.SaveChangesAsync();
    }
}
