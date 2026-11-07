using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Settlement.Api.Data;
using Settlement.Api.Events;
using Settlement.Api.Ledger;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-6: geçersiz satış/iade satır yazmaz ve kalıcı işlemde hata fırlatır (paylaşılan tüketici
/// yeniden dener, <c>MaxAttempts</c> sonunda DLQ + <c>settlement.event_rejected</c>).
/// </summary>
public class SettlementRejectionTests : IAsyncLifetime
{
    private SettlementDatabase _database = null!;

    private SettlementApiFactory _factory = null!;

    public async Task InitializeAsync()
    {
        _database = await SettlementDatabase.StartAsync();
        _factory = new SettlementApiFactory(_database.ConnectionString);
        _ = _factory.Services;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task AC_6_gecersiz_gross_satiri_reddedilir(string amount)
    {
        var gross = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        var eventId = Guid.NewGuid();
        var body = TestEventFactory.BookingConfirmed(eventId, Guid.NewGuid(), gross, "EUR");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DispatchAsync(body));

        Assert.Contains("settlement.event.invalid", exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
        Assert.Equal(0, await db.ProcessedEvents.CountAsync());
        Assert.Equal(0, await db.Bookings.CountAsync());
    }

    [Fact]
    public async Task AC_6_sifir_iade_tutari_reddedilir()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 10.00m);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DispatchAsync(TestEventFactory.PaymentRefunded(
                Guid.NewGuid(),
                bookingId,
                0m,
                10.00m,
                0m)));

        Assert.Contains("settlement.event.invalid", exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
    }

    [Fact]
    public async Task AC_6_bilinmeyen_booking_iadesi_reddedilir()
    {
        var bookingId = Guid.NewGuid();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DispatchAsync(TestEventFactory.PaymentRefunded(
                Guid.NewGuid(),
                bookingId,
                10.00m,
                10.00m,
                0m)));

        Assert.Contains("booking.not_found", exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
        Assert.Equal(0, await db.ProcessedEvents.CountAsync());
    }

    [Fact]
    public async Task AC_6_para_birimi_uyusmazligi_reddedilir()
    {
        var bookingId = Guid.NewGuid();
        await SeedSaleAsync(bookingId, 10.00m, currency: "EUR");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DispatchAsync(TestEventFactory.PaymentRefunded(
                Guid.NewGuid(),
                bookingId,
                10.00m,
                10.00m,
                0m,
                currency: "USD")));

        Assert.Contains("currency.mismatch", exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
        Assert.Equal(1, await db.ProcessedEvents.CountAsync());
    }

    [Fact]
    public async Task AC_7_bilinmeyen_zarf_tipi_reddedilir()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DispatchAsync(TestEventFactory.PaymentCaptured(Guid.NewGuid(), Guid.NewGuid(), 10.00m)));

        Assert.Contains(SettlementEventDispatcher.UnknownTypeCode, exception.Message, StringComparison.Ordinal);

        await using var db = _database.CreateDbContext();
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
    }

    private async Task<ConsumerHandlingResult> DispatchAsync(byte[] body)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<SettlementEventDispatcher>();

        return await dispatcher.HandleAsync(body, CancellationToken.None);
    }

    private async Task SeedSaleAsync(
        Guid bookingId,
        decimal gross,
        string currency = "EUR")
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var ledger = scope.ServiceProvider.GetRequiredService<SaleLedger>();

        var result = await ledger.RecordAsync(
            SettlementTestData.Sale(bookingId, gross, currency),
            CancellationToken.None);

        Assert.Equal(ConsumerHandlingResult.Processed, result);
    }
}
