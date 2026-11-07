using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Settlement.Api.Configuration;
using Settlement.Api.Data;
using Settlement.Api.Domain;
using Settlement.Api.Ledger;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>AC-1: <c>booking.confirmed</c> → tek satış satırı, komisyon, net ve oran snapshot'ı.</summary>
public class SaleLedgerTests : IAsyncLifetime
{
    private SettlementDatabase _database = null!;

    public async Task InitializeAsync() => _database = await SettlementDatabase.StartAsync();

    public async Task DisposeAsync() => await _database.DisposeAsync();

    public static IEnumerable<object[]> RoundingCases()
    {
        // gross, beklenen komisyon (Round(gross×0.15,2,AwayFromZero)), beklenen net
        yield return [0.01m, 0.00m, 0.01m];
        yield return [0.03m, 0.00m, 0.03m];
        yield return [0.05m, 0.01m, 0.04m];
        yield return [0.33m, 0.05m, 0.28m];
        yield return [45.00m, 6.75m, 38.25m];
        yield return [1_000_000.00m, 150_000.00m, 850_000.00m];
    }

    [Fact]
    public async Task AC_1_satis_satiri_komisyon_net_ve_snapshot()
    {
        await using var db = _database.CreateDbContext();
        var ledger = CreateLedger(db);
        var bookingId = Guid.NewGuid();
        var envelope = SettlementTestData.Sale(bookingId, 45.00m);

        var result = await ledger.RecordAsync(envelope, CancellationToken.None);

        Assert.Equal(ConsumerHandlingResult.Processed, result);

        var booking = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal(bookingId, booking.BookingId);
        Assert.Equal(TestEventFactory.DefaultVendorId, booking.VendorId);
        Assert.Equal("DE", booking.MarketId);
        Assert.Equal("EUR", booking.Currency);
        Assert.Equal(45.00m, booking.Gross);
        Assert.Equal(0.15m, booking.CommissionRate);
        Assert.Equal(envelope.OccurredAt, booking.ConfirmedAt);

        var entry = await db.LedgerEntries.AsNoTracking().SingleAsync();
        Assert.Equal(LedgerKinds.Sale, entry.Kind);
        Assert.Equal(45.00m, entry.Gross);
        Assert.Equal(6.75m, entry.Commission);
        Assert.Equal(38.25m, entry.VendorAmount);
        Assert.Equal(0.15m, entry.CommissionRate);
        Assert.Equal("EUR", entry.Currency);
        Assert.Equal(envelope.EventId, entry.SourceEventId);
        Assert.Equal(envelope.OccurredAt, entry.OccurredAt);

        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
        Assert.Equal(envelope.EventId, (await db.ProcessedEvents.SingleAsync()).EventId);
    }

    [Theory]
    [MemberData(nameof(RoundingCases))]
    public async Task AC_1_yuvarlama_ve_sinir_degerleri(
        decimal gross,
        decimal expectedCommission,
        decimal expectedNet)
    {
        await using var db = _database.CreateDbContext();
        var ledger = CreateLedger(db);

        var result = await ledger.RecordAsync(
            SettlementTestData.Sale(Guid.NewGuid(), gross),
            CancellationToken.None);

        Assert.Equal(ConsumerHandlingResult.Processed, result);

        var entry = await db.LedgerEntries.AsNoTracking().SingleAsync();
        Assert.Equal(expectedCommission, entry.Commission);
        Assert.Equal(expectedNet, entry.VendorAmount);
        Assert.Equal(gross, entry.Gross);
        Assert.Equal(gross - entry.Commission, entry.VendorAmount);
    }

    [Fact]
    public async Task AC_1_pazar_orani_satis_aninda_snapshotlanir()
    {
        await using var db = _database.CreateDbContext();
        var ledger = CreateLedger(db, SettlementTestData.Options(0.15m, ("DE", 0.20m)));

        await ledger.RecordAsync(
            SettlementTestData.Sale(Guid.NewGuid(), 100.00m),
            CancellationToken.None);

        var booking = await db.Bookings.AsNoTracking().SingleAsync();
        var entry = await db.LedgerEntries.AsNoTracking().SingleAsync();

        Assert.Equal(0.20m, booking.CommissionRate);
        Assert.Equal(0.20m, entry.CommissionRate);
        Assert.Equal(20.00m, entry.Commission);
        Assert.Equal(80.00m, entry.VendorAmount);
    }

    [Fact]
    public async Task AC_1_bilinmeyen_pazar_varsayilan_orani_kullanir()
    {
        await using var db = _database.CreateDbContext();
        var ledger = CreateLedger(db, SettlementTestData.Options(0.15m, ("DE", 0.20m)));

        await ledger.RecordAsync(
            SettlementTestData.Sale(Guid.NewGuid(), 100.00m, marketId: "XX"),
            CancellationToken.None);

        var booking = await db.Bookings.AsNoTracking().SingleAsync();
        Assert.Equal(0.15m, booking.CommissionRate);
    }

    [Fact]
    public async Task AC_1_farkli_eventId_ile_ikinci_satis_iki_satir_yazar()
    {
        await using var db = _database.CreateDbContext();
        var ledger = CreateLedger(db);
        var bookingId = Guid.NewGuid();

        var first = SettlementTestData.Sale(bookingId, 10.00m);
        var second = SettlementTestData.Sale(bookingId, 10.00m);

        Assert.Equal(
            ConsumerHandlingResult.Processed,
            await ledger.RecordAsync(first, CancellationToken.None));
        Assert.Equal(
            ConsumerHandlingResult.Processed,
            await ledger.RecordAsync(second, CancellationToken.None));

        Assert.Equal(1, await db.Bookings.CountAsync());
        Assert.Equal(2, await db.LedgerEntries.CountAsync());
        Assert.Equal(2, await db.ProcessedEvents.CountAsync());

        var sourceEvents = await db.LedgerEntries
            .AsNoTracking()
            .Select(entry => entry.SourceEventId)
            .ToListAsync();

        Assert.Contains(first.EventId, sourceEvents);
        Assert.Contains(second.EventId, sourceEvents);
    }

    private static SaleLedger CreateLedger(
        SettlementDbContext db,
        IOptions<SettlementOptions>? options = null)
        => new(
            db,
            options ?? SettlementTestData.Options(),
            new FixedTimeProvider(SettlementTestData.OccurredAt));
}
