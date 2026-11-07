using Microsoft.EntityFrameworkCore;
using Settlement.Api.Domain;
using Settlement.Api.Metrics;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>
/// AC-7/AC-9: gerçek RabbitMQ — iki olay tipi aynı kuyrukta deftere yazılır; bilinmeyen zarf tipi
/// DLQ'ya düşer; <c>payment.captured</c> hiç tüketilmez (D-P26-2).
/// </summary>
public class SettlementConsumerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task AC_9_booking_confirmed_ve_payment_refunded_deftere_yazilir()
    {
        await using var env = await SettlementTestEnvironment.StartAsync();

        var bookingId = Guid.NewGuid();
        var saleEventId = Guid.NewGuid();

        await env.Rabbit!.PublishBookingConfirmedAsync(
            TestEventFactory.BookingConfirmed(saleEventId, bookingId, 45.00m, "EUR"));

        await env.Metrics.WaitForAsync(SettlementMetrics.SaleRecordedTotalName, 1, Timeout);

        await env.Rabbit.PublishPaymentRefundedAsync(
            TestEventFactory.PaymentRefunded(Guid.NewGuid(), bookingId, 45.00m, 45.00m, 0m));

        await env.Metrics.WaitForAsync(SettlementMetrics.RefundRecordedTotalName, 1, Timeout);

        await using var db = env.Database.CreateDbContext();
        var entries = await db.LedgerEntries
            .AsNoTracking()
            .OrderBy(entry => entry.Kind)
            .ThenBy(entry => entry.CreatedAt)
            .ToListAsync();

        Assert.Equal(2, entries.Count);

        var sale = entries.Single(entry => entry.Kind == LedgerKinds.Sale);
        Assert.Equal(45.00m, sale.Gross);
        Assert.Equal(6.75m, sale.Commission);
        Assert.Equal(38.25m, sale.VendorAmount);
        Assert.Equal(saleEventId, sale.SourceEventId);

        var refund = entries.Single(entry => entry.Kind == LedgerKinds.Refund);
        Assert.Equal(-45.00m, refund.Gross);
        Assert.Equal(-6.75m, refund.Commission);
        Assert.Equal(-38.25m, refund.VendorAmount);

        Assert.Equal(2, await db.ProcessedEvents.CountAsync());
        Assert.Equal(1, await db.Bookings.CountAsync());

        Assert.Equal(1L, env.Metrics.Value(SettlementMetrics.SaleRecordedTotalName));
        Assert.Equal(1L, env.Metrics.Value(SettlementMetrics.RefundRecordedTotalName));

        Assert.Contains("settlement.sale_recorded", env.Logs.Join(), StringComparison.Ordinal);
        Assert.Contains("settlement.refund_recorded", env.Logs.Join(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AC_9_payment_captured_yok_sayilir()
    {
        await using var env = await SettlementTestEnvironment.StartAsync();

        var firstBookingId = Guid.NewGuid();
        var capturedBookingId = Guid.NewGuid();
        var finalBookingId = Guid.NewGuid();

        await env.Rabbit!.PublishBookingConfirmedAsync(
            TestEventFactory.BookingConfirmed(Guid.NewGuid(), firstBookingId, 10.00m, "EUR"));
        await env.Metrics.WaitForAsync(SettlementMetrics.SaleRecordedTotalName, 1, Timeout);

        // Kuyruk yalnız booking.confirmed + payment.refunded anahtarlarına bağlı; captured
        // yayınlansa bile Settlement'a teslim edilmez (D-P26-2).
        await env.Rabbit.PublishPaymentCapturedAsync(
            TestEventFactory.PaymentCaptured(Guid.NewGuid(), capturedBookingId, 10.00m));

        // Bariyer: aynı exchange'e yayınlanan sonraki geçerli satış işlendiğinde captured'ın da
        // sırası gelmiş olur; yine de hiçbir satır yazılmamış olmalı.
        await env.Rabbit.PublishBookingConfirmedAsync(
            TestEventFactory.BookingConfirmed(Guid.NewGuid(), finalBookingId, 20.00m, "EUR"));
        await env.Metrics.WaitForAsync(SettlementMetrics.SaleRecordedTotalName, 2, Timeout);

        await using var db = env.Database.CreateDbContext();

        Assert.Equal(2, await db.Bookings.CountAsync());
        Assert.Equal(2, await db.LedgerEntries.CountAsync());
        Assert.Equal(2, await db.ProcessedEvents.CountAsync());
        Assert.False(await db.Bookings.AnyAsync(booking => booking.BookingId == capturedBookingId));
        Assert.Equal(0L, env.Metrics.Value(SettlementMetrics.RejectedTotalName));
    }

    [Fact]
    public async Task AC_7_bilinmeyen_zarf_tipi_dlq_ve_rejected_log()
    {
        await using var env = await SettlementTestEnvironment.StartAsync();

        await env.Rabbit!.PublishAsync(
            RabbitTestBroker.BookingConfirmedKey,
            TestEventFactory.UnknownType(Guid.NewGuid()));

        await env.Metrics.WaitForAsync(SettlementMetrics.RejectedTotalName, 1, Timeout);

        var deadLetter = await env.Rabbit.GetFromDeadLetterAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(3, RabbitTestBroker.ReadHeaderInt(deadLetter.BasicProperties.Headers, "attempts"));
        Assert.Equal(
            env.QueueName,
            RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-original-queue"));

        var reason = RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-reason");
        Assert.Contains("unknown_type", reason, StringComparison.Ordinal);
        Assert.Contains("settlement.event_rejected", env.Logs.Join(), StringComparison.Ordinal);

        // Ana kuyruk akmaya devam eder: sonraki geçerli olay işlenir.
        var bookingId = Guid.NewGuid();
        await env.Rabbit.PublishBookingConfirmedAsync(
            TestEventFactory.BookingConfirmed(Guid.NewGuid(), bookingId, 45.00m, "EUR"));

        await env.Metrics.WaitForAsync(SettlementMetrics.SaleRecordedTotalName, 1, Timeout);

        await using var db = env.Database.CreateDbContext();
        Assert.True(await db.Bookings.AnyAsync(booking => booking.BookingId == bookingId));
    }

    [Fact]
    public async Task AC_6_gecersiz_iade_mal_attempts_sonunda_dlq_ve_log()
    {
        await using var env = await SettlementTestEnvironment.StartAsync();

        await env.Rabbit!.PublishPaymentRefundedAsync(
            TestEventFactory.PaymentRefunded(Guid.NewGuid(), Guid.NewGuid(), 10.00m, 10.00m, 0m));

        await env.Metrics.WaitForAsync(SettlementMetrics.RejectedTotalName, 1, Timeout);

        var deadLetter = await env.Rabbit.GetFromDeadLetterAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(3, RabbitTestBroker.ReadHeaderInt(deadLetter.BasicProperties.Headers, "attempts"));
        Assert.Equal(
            env.QueueName,
            RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-original-queue"));

        var reason = RabbitTestBroker.ReadHeaderString(deadLetter.BasicProperties.Headers, "x-reason");
        Assert.Contains("booking.not_found", reason, StringComparison.Ordinal);

        var logs = env.Logs.Join();
        Assert.Contains("settlement.event_rejected", logs, StringComparison.Ordinal);
        Assert.Contains("booking.not_found", logs, StringComparison.Ordinal);

        await using var db = env.Database.CreateDbContext();
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
        Assert.Equal(0, await db.ProcessedEvents.CountAsync());
    }
}
