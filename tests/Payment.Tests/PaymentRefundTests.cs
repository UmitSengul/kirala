using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payment.Api.Payments;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-7, AC-8: iade idempotency'si, tutar sınırları ve <c>payment.refunded</c> zarfı.</summary>
[Collection("payment-db")]
public class PaymentRefundTests(PaymentFixture fixture)
{
    [Fact]
    public async Task AC_7_iade_ve_idempotent()
    {
        var provider = new CountingPaymentProvider();
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var bookingId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var (paymentId, _) = await AuthorizeAndCaptureAsync(client, bookingId, customerId);

        var refundKey = Guid.NewGuid().ToString("D");
        var request = new { reason = "customer_cancelled" };

        var refund = await PaymentHttp.RefundAsync(client, paymentId, refundKey, request);

        Assert.Equal(HttpStatusCode.OK, refund.Status);
        Assert.Equal("Refunded", PaymentHttp.Status(refund.Body));
        Assert.Equal(paymentId, refund.Body.GetProperty("paymentId").GetGuid());
        Assert.Equal(45.00m, PaymentHttp.Amount(refund.Body));
        Assert.Equal("EUR", PaymentHttp.Currency(refund.Body));
        Assert.Equal(1, provider.RefundCalls);

        var refundId = PaymentHttp.Id(refund.Body);

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(
                1,
                await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

            var stored = await db.Refunds.AsNoTracking().SingleAsync(candidate => candidate.Id == refundId);

            Assert.Equal(RefundStatus.Refunded, stored.Status);
            Assert.Equal("customer_cancelled", stored.Reason);
            Assert.Equal(45.00m, stored.Amount);
            Assert.Equal("EUR", stored.Currency);

            Assert.Equal(
                PaymentStatus.Refunded,
                (await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId)).Status);

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            var refunded = PaymentOutboxReader.ForPayment(messages, paymentId)
                .Where(message => message.Type == "payment.refunded")
                .ToList();

            Assert.Single(refunded);

            using var document = JsonDocument.Parse(refunded[0].Payload);
            var root = document.RootElement;

            Assert.Equal(
                new[] { "eventId", "occurredAt", "payload", "producer", "schemaVersion", "traceId", "type" },
                PaymentHttp.Names(root));
            Assert.Equal("payment.refunded", root.GetProperty("type").GetString());
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("payment", root.GetProperty("producer").GetString());

            var payload = root.GetProperty("payload");

            Assert.Equal(
                new[] { "amount", "bookingId", "customerId", "paymentId", "reason", "refundId" },
                PaymentHttp.Names(payload));
            Assert.Equal(paymentId, payload.GetProperty("paymentId").GetGuid());
            Assert.Equal(refundId, payload.GetProperty("refundId").GetGuid());
            Assert.Equal(bookingId, payload.GetProperty("bookingId").GetGuid());
            Assert.Equal(customerId, payload.GetProperty("customerId").GetGuid());
            Assert.Equal("customer_cancelled", payload.GetProperty("reason").GetString());
            Assert.Equal(45.00m, payload.GetProperty("amount").GetProperty("amount").GetDecimal());
            Assert.Equal("EUR", payload.GetProperty("amount").GetProperty("currency").GetString());
        }

        // AC-7: aynı anahtar → aynı refundId, tek kayıt, tek olay.
        var replay = await PaymentHttp.RefundAsync(client, paymentId, refundKey, request);

        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(refundId, PaymentHttp.Id(replay.Body));

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(
                1,
                await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Single(
                PaymentOutboxReader.ForPayment(messages, paymentId),
                message => message.Type == "payment.refunded");
        }

        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal(HttpStatusCode.OK, fetched.Status);
        Assert.Equal("Refunded", PaymentHttp.Status(fetched.Body));
    }

    [Fact]
    public async Task AC_8_iade_tutari_asamaz()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(client, Guid.NewGuid(), Guid.NewGuid());

        var response = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 45.01m, reason = "other" });

        Assert.Equal(HttpStatusCode.BadRequest, response.Status);
        Assert.Equal("refund.exceeds_amount", PaymentHttp.Code(response.Body));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(
            PaymentStatus.Captured,
            (await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId)).Status);
        Assert.Equal(0, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var captured = PaymentOutboxReader.ForPayment(messages, paymentId);

        Assert.Single(captured);
        Assert.Equal("payment.captured", captured[0].Type);
    }

    [Fact]
    public async Task AC_8_kismi_iade_reddedilir()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(client, Guid.NewGuid(), Guid.NewGuid());

        // D-P5-3 rev 2: tam − 0,01 kısmi iadedir; ödeme Captured kalır, kayıt/olay yazılmaz.
        var partial = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 44.99m, reason = "other" });

        Assert.Equal(HttpStatusCode.BadRequest, partial.Status);
        Assert.Equal("refund.partial_not_allowed", PaymentHttp.Code(partial.Body));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(
            PaymentStatus.Captured,
            (await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId)).Status);
        Assert.Equal(0, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var paymentEvents = PaymentOutboxReader.ForPayment(messages, paymentId);

        Assert.Single(paymentEvents);
        Assert.Equal("payment.captured", paymentEvents[0].Type);
        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal("Captured", PaymentHttp.Status(fetched.Body));
    }

    [Fact]
    public async Task AC_8_iade_alt_sinir_ve_sifir()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(client, Guid.NewGuid(), Guid.NewGuid());

        // 0 reddedilir: iade tutarı pozitif olmalı (kısmi kontrolünden önce).
        var rejected = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 0m, reason = "other" });

        Assert.Equal(HttpStatusCode.BadRequest, rejected.Status);
        Assert.Equal("amount.invalid", PaymentHttp.Code(rejected.Body));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(
            PaymentStatus.Captured,
            (await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId)).Status);
        Assert.Equal(0, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));
    }

    private static async Task<(Guid PaymentId, Guid BookingId)> AuthorizeAndCaptureAsync(
        HttpClient client,
        Guid bookingId,
        Guid customerId)
    {
        var authorized = await PaymentHttp.AuthorizeAsync(client, Guid.NewGuid().ToString("D"), new
        {
            bookingId,
            customerId,
            amount = 45.00m,
            currency = "EUR",
        });

        Assert.Equal(HttpStatusCode.Created, authorized.Status);
        var paymentId = PaymentHttp.Id(authorized.Body);

        var captured = await PaymentHttp.CaptureAsync(client, paymentId, Guid.NewGuid().ToString("D"));
        Assert.Equal(HttpStatusCode.OK, captured.Status);

        return (paymentId, bookingId);
    }
}
