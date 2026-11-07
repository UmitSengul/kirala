using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Kirala.Auth;
using Settlement.Api.Domain;
using Settlement.Api.Ledger;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// P20-C API test tabanı: her test sınıfı taze Postgres + kendi Settlement host'u ile çalışır.
/// Token'lar gerçek RS256 imzasıyla üretilir (P20-B deseni). Satıcı kimliği token <c>sub</c>'ıdır.
/// </summary>
public abstract class PayoutApiTestBase : IAsyncLifetime
{
    protected SettlementDatabase Database { get; private set; } = null!;

    protected SettlementApiFactory Factory { get; private set; } = null!;

    protected HttpClient Client { get; private set; } = null!;

    /// <summary>Admin karar testleri deterministik <c>decided_at</c> için ezer.</summary>
    protected virtual TimeProvider? Clock => null;

    public async Task InitializeAsync()
    {
        Database = await SettlementDatabase.StartAsync();
        Factory = new SettlementApiFactory(Database.ConnectionString, timeProvider: Clock);
        Client = Factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        await Database.DisposeAsync();
    }

    /// <summary>Admin <c>sub</c>'ı GUID olmalı: <c>decided_by</c> bu değeri taşır (AC-5).</summary>
    protected static readonly Guid AdminId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    protected static string VendorToken(Guid vendorId)
        => TestTokens.CreateWithRoles(vendorId.ToString(), AuthRoles.Vendor);

    protected static string AdminToken(string? subject = null)
        => TestTokens.CreateWithRoles(subject ?? AdminId.ToString(), AuthRoles.Admin);

    protected static string CustomerToken()
        => TestTokens.CreateWithRoles("demo@kirala.test", AuthRoles.Customer);

    protected async Task<HttpResponseMessage> GetAsync(string path, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await Client.SendAsync(request);
    }

    protected async Task<HttpResponseMessage> PostAsync(
        string path,
        string? token,
        object? body = null,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await Client.SendAsync(request);
    }

    protected static async Task<string> ReadCodeAsync(HttpResponseMessage response)
    {
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        return payload.GetProperty("code").GetString() ?? string.Empty;
    }

    protected static decimal Money(JsonElement element, string property)
        => element.GetProperty(property).GetDecimal();

    /// <summary>Satış satırı: brüt + %15 komisyon + net (P20-B işaret kuralı).</summary>
    protected async Task SeedSaleAsync(
        Guid vendorId,
        decimal gross,
        string currency = "EUR",
        DateTimeOffset? at = null)
    {
        var when = at ?? DateTimeOffset.UnixEpoch.AddHours(1);
        var commission = MoneyMath.Commission(gross, 0.15m);

        await using var db = Database.CreateDbContext();
        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            BookingId = Guid.NewGuid(),
            VendorId = vendorId,
            MarketId = "DE",
            Kind = LedgerKinds.Sale,
            Gross = gross,
            Commission = commission,
            VendorAmount = gross - commission,
            Currency = currency,
            CommissionRate = 0.15m,
            OccurredAt = when,
            SourceEventId = Guid.NewGuid(),
            CreatedAt = when,
        });

        await db.SaveChangesAsync();
    }

    /// <summary>İade ters kaydı: negatif brüt/komisyon/net.</summary>
    protected async Task SeedRefundAsync(
        Guid vendorId,
        decimal refundGross,
        string currency = "EUR",
        DateTimeOffset? at = null)
    {
        var when = at ?? DateTimeOffset.UnixEpoch.AddHours(2);
        var commissionReversed = MoneyMath.Commission(refundGross, 0.15m);

        await using var db = Database.CreateDbContext();
        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            BookingId = Guid.NewGuid(),
            VendorId = vendorId,
            MarketId = "DE",
            Kind = LedgerKinds.Refund,
            Gross = -refundGross,
            Commission = -commissionReversed,
            VendorAmount = -(refundGross - commissionReversed),
            Currency = currency,
            CommissionRate = 0.15m,
            OccurredAt = when,
            SourceEventId = Guid.NewGuid(),
            CreatedAt = when,
        });

        await db.SaveChangesAsync();
    }

    /// <summary>Bakiye testleri için doğrudan payout satırı (API akışını atlar).</summary>
    protected async Task SeedPayoutAsync(
        Guid vendorId,
        decimal amount,
        string currency,
        string status,
        string? idempotencyKey = null,
        DateTimeOffset? at = null)
    {
        var when = at ?? DateTimeOffset.UnixEpoch.AddHours(3);

        await using var db = Database.CreateDbContext();
        db.PayoutRequests.Add(new PayoutRequest
        {
            Id = Guid.NewGuid(),
            VendorId = vendorId,
            Currency = currency,
            Amount = amount,
            Status = status,
            IdempotencyKey = idempotencyKey ?? Guid.NewGuid().ToString("N"),
            RequestedAt = when,
            CreatedAt = when,
            DecidedAt = status == PayoutStatuses.Requested ? null : when,
            DecidedBy = status == PayoutStatuses.Requested ? null : Guid.NewGuid(),
        });

        await db.SaveChangesAsync();
    }
}
