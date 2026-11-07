using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Settlement.Api.Data;
using Settlement.Api.Domain;
using Settlement.Api.Ledger;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>AC-3/AC-4: iade ters kaydı, komisyon iadesi, kalan komisyon kırpması ve snapshot oranı.</summary>
public class RefundLedgerTests : IAsyncLifetime
{
    private SettlementDatabase _database = null!;

    public async Task InitializeAsync() => _database = await SettlementDatabase.StartAsync();

    public async Task DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task AC_3_tam_iade_komisyonun_tamamini_dondurur()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 45.00m);

        var result = await RefundAsync(bookingId, 45.00m);

        Assert.Equal(ConsumerHandlingResult.Processed, result);

        await using var db = _database.CreateDbContext();

        var refund = await db.LedgerEntries
            .AsNoTracking()
            .SingleAsync(entry => entry.Kind == LedgerKinds.Refund);

        Assert.Equal(-45.00m, refund.Gross);
        Assert.Equal(-6.75m, refund.Commission);
        Assert.Equal(-38.25m, refund.VendorAmount);
        Assert.Equal(0.15m, refund.CommissionRate);
        Assert.Equal("EUR", refund.Currency);
        Assert.Equal(bookingId, refund.BookingId);

        var summary = await new SettlementQueries(db).GetSummaryAsync(
            TestEventFactory.DefaultVendorId,
            CancellationToken.None);

        var eur = Assert.Single(summary.Currencies);
        Assert.Equal("EUR", eur.Currency);
        Assert.Equal(45.00m, eur.GrossSales);
        Assert.Equal(45.00m, eur.Refunds);
        Assert.Equal(6.75m, eur.Commission);
        Assert.Equal(6.75m, eur.CommissionReversed);
        Assert.Equal(0.00m, eur.NetEarnings);
    }

    [Fact]
    public async Task AC_3_iade_snapshot_oranini_kullanir()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 100.00m, rate: 0.20m);

        await RefundAsync(bookingId, 100.00m);

        await using var db = _database.CreateDbContext();
        var refund = await db.LedgerEntries
            .AsNoTracking()
            .SingleAsync(entry => entry.Kind == LedgerKinds.Refund);

        // RefundLedger'ın yapılandırma okumadığı, booking'teki snapshot'ı kullandığı görülür:
        // satış 0.20 ile yapıldı; iade de 0.20 üzerinden ters kayıt yazar.
        Assert.Equal(0.20m, refund.CommissionRate);
        Assert.Equal(-20.00m, refund.Commission);
        Assert.Equal(-80.00m, refund.VendorAmount);
    }

    [Fact]
    public async Task AC_4_kismi_iadeler_orantili_ve_son_iade_kalan_kapatir()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 10.00m);

        await RefundAsync(bookingId, 4.00m);
        await RefundAsync(bookingId, 6.00m);

        await using var db = _database.CreateDbContext();
        var refunds = await db.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.Kind == LedgerKinds.Refund)
            .ToListAsync();

        Assert.Equal(2, refunds.Count);
        Assert.Contains(refunds, entry => entry.Commission == -0.60m && entry.VendorAmount == -3.40m);
        Assert.Contains(refunds, entry => entry.Commission == -0.90m && entry.VendorAmount == -5.10m);

        var totalCommission = await db.LedgerEntries.SumAsync(entry => entry.Commission);
        Assert.Equal(0.00m, totalCommission);

        var summary = await new SettlementQueries(db).GetSummaryAsync(
            TestEventFactory.DefaultVendorId,
            CancellationToken.None);

        var eur = Assert.Single(summary.Currencies);
        Assert.Equal(1.50m, eur.Commission);
        Assert.Equal(1.50m, eur.CommissionReversed);
        Assert.Equal(0.00m, eur.NetEarnings);
    }

    [Fact]
    public async Task AC_4_yuvarlama_farki_son_iadede_kapanir()
    {
        var bookingId = Guid.NewGuid();

        // 0.33 × 0.15 = 0.0495 → 0.05 komisyon. 0.05'lik iadeler 0.01 ters kayıt üretir; altıncı
        // iadede kalan komisyon 0 olduğu için kırpılır ve toplam ters kayıt = toplam komisyon olur.
        await SeedSaleAsync(bookingId, 0.33m);

        for (var index = 0; index < 6; index++)
        {
            await RefundAsync(bookingId, 0.05m);
        }

        await RefundAsync(bookingId, 0.03m);

        await using var db = _database.CreateDbContext();
        var refunds = await db.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.Kind == LedgerKinds.Refund)
            .ToListAsync();

        Assert.Equal(7, refunds.Count);
        Assert.Equal(5, refunds.Count(entry => entry.Commission == -0.01m));
        Assert.Equal(2, refunds.Count(entry => entry.Commission == 0.00m));

        var totalReversed = -refunds.Sum(entry => entry.Commission);
        Assert.Equal(0.05m, totalReversed);
        Assert.Equal(0.00m, await db.LedgerEntries.SumAsync(entry => entry.Commission));
        Assert.Equal(0.00m, await db.LedgerEntries.SumAsync(entry => entry.VendorAmount));
    }

    [Fact]
    public async Task AC_4_kucuk_iade_yuvarlama_siniri()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 10.00m);

        // 0.01 × 0.15 = 0.0015 → 0.00 ters kayıt (AwayFromZero 0.00'a yuvarlar).
        await RefundAsync(bookingId, 0.01m);

        await using var db = _database.CreateDbContext();
        var refund = await db.LedgerEntries
            .AsNoTracking()
            .SingleAsync(entry => entry.Kind == LedgerKinds.Refund);

        Assert.Equal(-0.01m, refund.Gross);
        Assert.Equal(0.00m, refund.Commission);
        Assert.Equal(-0.01m, refund.VendorAmount);
    }

    [Fact]
    public async Task AC_6_bilinmeyen_booking_iadesi_reddedilir_ve_satir_yazmaz()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RefundAsync(Guid.NewGuid(), 10.00m));

        Assert.Contains("booking.not_found", exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
        Assert.Equal(0, await db.ProcessedEvents.CountAsync());
    }

    [Fact]
    public async Task AC_6_para_birimi_uyusmazligi_reddedilir_ve_satir_yazmaz()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 10.00m, currency: "EUR");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RefundAsync(bookingId, 10.00m, currency: "USD"));

        Assert.Contains("currency.mismatch", exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
    }

    private async Task SeedSaleAsync(
        Guid bookingId,
        decimal gross,
        string currency = "EUR",
        decimal rate = 0.15m)
    {
        await using var db = _database.CreateDbContext();
        var ledger = new SaleLedger(
            db,
            SettlementTestData.Options(0.15m, ("DE", rate)),
            new FixedTimeProvider(SettlementTestData.OccurredAt));

        var result = await ledger.RecordAsync(
            SettlementTestData.Sale(bookingId, gross, currency),
            CancellationToken.None);

        Assert.Equal(ConsumerHandlingResult.Processed, result);
    }

    private async Task<ConsumerHandlingResult> RefundAsync(
        Guid bookingId,
        decimal amount,
        string currency = "EUR")
    {
        await using var db = _database.CreateDbContext();
        var ledger = new RefundLedger(db, new FixedTimeProvider(SettlementTestData.RefundOccurredAt));

        return await ledger.RecordAsync(
            SettlementTestData.Refund(bookingId, amount, currency),
            CancellationToken.None);
    }
}
