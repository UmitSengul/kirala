using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Settlement.Api.Data;
using Settlement.Api.Domain;
using Settlement.Api.Ledger;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-5: aynı <c>eventId</c> tek satır üretir; inbox + <c>source_event_id</c> unique iki katmanlı
/// idempotency sağlar (D-P26-6). İki paralel işleme de tek satır bırakır.
/// </summary>
public class SettlementIdempotencyTests : IAsyncLifetime
{
    private SettlementDatabase _database = null!;

    public async Task InitializeAsync() => _database = await SettlementDatabase.StartAsync();

    public async Task DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task AC_5_ayni_event_iki_kez_tek_satir()
    {
        var envelope = SettlementTestData.Sale(Guid.NewGuid(), 45.00m);

        Assert.Equal(ConsumerHandlingResult.Processed, await RecordSaleAsync(envelope));
        Assert.Equal(ConsumerHandlingResult.Duplicate, await RecordSaleAsync(envelope));

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
        Assert.Equal(1, await db.Bookings.CountAsync());
    }

    [Fact]
    public async Task AC_5_ayni_event_uc_kez_tek_satir()
    {
        var envelope = SettlementTestData.Sale(Guid.NewGuid(), 45.00m);

        Assert.Equal(ConsumerHandlingResult.Processed, await RecordSaleAsync(envelope));
        Assert.Equal(ConsumerHandlingResult.Duplicate, await RecordSaleAsync(envelope));
        Assert.Equal(ConsumerHandlingResult.Duplicate, await RecordSaleAsync(envelope));

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
    }

    [Fact]
    public async Task AC_5_paralel_iki_isleme_tek_satir()
    {
        var envelope = SettlementTestData.Sale(Guid.NewGuid(), 45.00m);

        var results = await Task.WhenAll(
            RecordSaleAsync(envelope),
            RecordSaleAsync(envelope));

        Assert.Contains(ConsumerHandlingResult.Processed, results);
        Assert.Contains(ConsumerHandlingResult.Duplicate, results);

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
        Assert.Equal(1, await db.Bookings.CountAsync());
    }

    [Fact]
    public async Task AC_5_ayni_iade_eventi_tek_ters_kayit()
    {
        var bookingId = Guid.NewGuid();
        Assert.Equal(
            ConsumerHandlingResult.Processed,
            await RecordSaleAsync(SettlementTestData.Sale(bookingId, 45.00m)));

        var refund = SettlementTestData.Refund(bookingId, 45.00m);

        Assert.Equal(ConsumerHandlingResult.Processed, await RecordRefundAsync(refund));
        Assert.Equal(ConsumerHandlingResult.Duplicate, await RecordRefundAsync(refund));

        await using var db = _database.CreateDbContext();
        Assert.Equal(2, await db.LedgerEntries.CountAsync());
        Assert.Equal(2, await db.ProcessedEvents.CountAsync());
        Assert.Equal(1, await db.LedgerEntries.CountAsync(entry => entry.Kind == LedgerKinds.Refund));
    }

    private async Task<ConsumerHandlingResult> RecordSaleAsync(
        Settlement.Api.Events.BookingConfirmedEnvelope envelope)
    {
        await using var db = _database.CreateDbContext();
        var ledger = new SaleLedger(
            db,
            SettlementTestData.Options(),
            new FixedTimeProvider(SettlementTestData.OccurredAt));

        return await ledger.RecordAsync(envelope, CancellationToken.None);
    }

    private async Task<ConsumerHandlingResult> RecordRefundAsync(
        Settlement.Api.Events.PaymentRefundedEnvelope envelope)
    {
        await using var db = _database.CreateDbContext();
        var ledger = new RefundLedger(db, new FixedTimeProvider(SettlementTestData.RefundOccurredAt));

        return await ledger.RecordAsync(envelope, CancellationToken.None);
    }
}
