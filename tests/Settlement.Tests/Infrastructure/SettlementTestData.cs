using Microsoft.Extensions.Options;
using Settlement.Api.Configuration;
using Settlement.Api.Events;

namespace Settlement.Tests.Infrastructure;

/// <summary>Testlerin kullandığı v1 zarfları ve komisyon ayarları.</summary>
public static class SettlementTestData
{
    public static readonly DateTimeOffset OccurredAt =
        new(2026, 11, 8, 10, 0, 0, TimeSpan.Zero);

    public static readonly DateTimeOffset RefundOccurredAt =
        new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

    public static BookingConfirmedEnvelope Sale(
        Guid bookingId,
        decimal amount,
        string currency = "EUR",
        string marketId = "DE",
        Guid? vendorId = null,
        Guid? eventId = null,
        DateTimeOffset? occurredAt = null)
        => new(
            eventId ?? Guid.NewGuid(),
            "booking.confirmed",
            1,
            occurredAt ?? OccurredAt,
            "booking",
            "test-trace",
            new BookingConfirmedPayload(
                bookingId,
                TestEventFactory.DefaultItemId,
                Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
                vendorId ?? TestEventFactory.DefaultVendorId,
                marketId,
                new EventPeriod(OccurredAt, OccurredAt.AddHours(2)),
                new EventMoney(amount, currency)));

    public static PaymentRefundedEnvelope Refund(
        Guid bookingId,
        decimal amount,
        string currency = "EUR",
        Guid? eventId = null,
        Guid? refundId = null,
        DateTimeOffset? occurredAt = null)
        => new(
            eventId ?? Guid.NewGuid(),
            "payment.refunded",
            1,
            occurredAt ?? RefundOccurredAt,
            "payment",
            "test-trace",
            new PaymentRefundedPayload(
                Guid.Parse("cccccccc-0000-0000-0000-000000000001"),
                refundId ?? Guid.NewGuid(),
                bookingId,
                Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"),
                new EventMoney(amount, currency),
                new EventMoney(amount, currency),
                new EventMoney(0m, currency),
                "customer_cancelled"));

    public static IOptions<SettlementOptions> Options(
        decimal defaultRate = SettlementOptions.DefaultCommissionRateValue,
        params (string Market, decimal Rate)[] rates)
    {
        var options = new SettlementOptions
        {
            DefaultCommissionRate = defaultRate,
        };

        foreach (var (market, rate) in rates)
        {
            options.CommissionRates[market] = rate;
        }

        return Microsoft.Extensions.Options.Options.Create(options);
    }
}
