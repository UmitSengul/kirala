using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Payment.Api.Payments;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>
/// P17 AC-1…AC-8: kısmi iade, kalan bakiye, idempotency, sağlayıcı hatası ve
/// <c>payment.refunded</c> olay/sözleşme alanları.
/// </summary>
[Collection("payment-db")]
public class PaymentRefundTests(PaymentFixture fixture)
{
    private const decimal Hundred = 100.00m;

    [Fact]
    public async Task AC_1_kismi_iade_kabul_edilir()
    {
        var provider = new CountingPaymentProvider();
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var refund = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 30.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.OK, refund.Status);
        Assert.Equal("Refunded", PaymentHttp.Status(refund.Body));
        Assert.Equal(paymentId, refund.Body.GetProperty("paymentId").GetGuid());
        Assert.Equal(30.00m, PaymentHttp.Amount(refund.Body));
        Assert.Equal("EUR", PaymentHttp.Currency(refund.Body));
        Assert.Equal(1, provider.RefundCalls);

        // AC-1: GET Payment aynı durum/bakiye değerlerini gösterir.
        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal(HttpStatusCode.OK, fetched.Status);
        Assert.Equal("PartiallyRefunded", PaymentHttp.Status(fetched.Body));
        Assert.Equal(30.00m, PaymentHttp.RefundedAmount(fetched.Body));
        Assert.Equal(Hundred, PaymentHttp.Amount(fetched.Body));
        Assert.Equal("EUR", fetched.Body.GetProperty("refundedAmount").GetProperty("currency").GetString());

        await using var db = fixture.CreateDbContext();

        var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.PartiallyRefunded, stored.Status);
        Assert.Equal(30.00m, stored.RefundedAmount);
        Assert.Equal(1, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));
    }

    [Fact]
    public async Task AC_1_usd_iadesi_odemenin_para_birimini_korur()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred,
            "USD");

        // Gövdede currency yok; iade ödemenin para birimini kullanır.
        var refund = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 30.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.OK, refund.Status);
        Assert.Equal("USD", PaymentHttp.Currency(refund.Body));

        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal("USD", fetched.Body.GetProperty("refundedAmount").GetProperty("currency").GetString());

        await using var db = fixture.CreateDbContext();

        var stored = await db.Refunds.AsNoTracking()
            .SingleAsync(candidate => candidate.PaymentId == paymentId);
        Assert.Equal("USD", stored.Currency);
        Assert.Equal(30.00m, stored.Amount);
    }

    [Fact]
    public async Task AC_2_tam_iade_ve_idempotent()
    {
        var provider = new CountingPaymentProvider();
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var bookingId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            bookingId,
            customerId,
            45.00m);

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

            var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
            Assert.Equal(PaymentStatus.Refunded, payment.Status);
            Assert.Equal(45.00m, payment.RefundedAmount);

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
                new[]
                {
                    "amount", "bookingId", "customerId", "paymentId", "reason", "refundId",
                    "refundedAmount", "remainingAmount",
                },
                PaymentHttp.Names(payload));
            Assert.Equal(paymentId, payload.GetProperty("paymentId").GetGuid());
            Assert.Equal(refundId, payload.GetProperty("refundId").GetGuid());
            Assert.Equal(bookingId, payload.GetProperty("bookingId").GetGuid());
            Assert.Equal(customerId, payload.GetProperty("customerId").GetGuid());
            Assert.Equal("customer_cancelled", payload.GetProperty("reason").GetString());
            Assert.Equal(45.00m, payload.GetProperty("amount").GetProperty("amount").GetDecimal());
            Assert.Equal("EUR", payload.GetProperty("amount").GetProperty("currency").GetString());
            Assert.Equal(45.00m, payload.GetProperty("refundedAmount").GetProperty("amount").GetDecimal());
            Assert.Equal(0m, payload.GetProperty("remainingAmount").GetProperty("amount").GetDecimal());
        }

        // AC-4: aynı anahtar → aynı refundId, tek kayıt, tek olay, ikinci sağlayıcı çağrısı yok.
        var replay = await PaymentHttp.RefundAsync(client, paymentId, refundKey, request);

        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(refundId, PaymentHttp.Id(replay.Body));
        Assert.Equal(1, provider.RefundCalls);

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(
                1,
                await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

            var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
            Assert.Equal(45.00m, payment.RefundedAmount);

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Single(
                PaymentOutboxReader.ForPayment(messages, paymentId),
                message => message.Type == "payment.refunded");
        }

        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal(HttpStatusCode.OK, fetched.Status);
        Assert.Equal("Refunded", PaymentHttp.Status(fetched.Body));
        Assert.Equal(45.00m, PaymentHttp.RefundedAmount(fetched.Body));
    }

    [Fact]
    public async Task AC_2_tamamlama_ve_kalan_asimi()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var first = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 30.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(30.00m, PaymentHttp.Amount(first.Body));

        // AC-2 sınır: amount = kalan (70) tamamlar.
        var second = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 70.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.OK, second.Status);
        Assert.Equal(70.00m, PaymentHttp.Amount(second.Body));

        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal("Refunded", PaymentHttp.Status(fetched.Body));
        Assert.Equal(Hundred, PaymentHttp.RefundedAmount(fetched.Body));

        // AC-2 sınır: kalan + 0,01 → 409 (eski 400 davranışı P17 ile 409 oldu).
        var overflow = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 0.01m, reason = "other" });

        Assert.Equal(HttpStatusCode.Conflict, overflow.Status);
        Assert.Equal("refund.exceeds_amount", PaymentHttp.Code(overflow.Body));

        await using var db = fixture.CreateDbContext();

        var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Equal(Hundred, payment.RefundedAmount);
        Assert.Equal(2, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Equal(
            2,
            PaymentOutboxReader.ForPayment(messages, paymentId)
                .Count(message => message.Type == "payment.refunded"));
    }

    [Fact]
    public async Task AC_3_tutsuz_iade_kalan_bakiye()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        // AC-3: 30 iade sonrası tutarsız istek kalan 70'i iade eder.
        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var partial = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 30.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.OK, partial.Status);

        var remainder = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { reason = "other" });

        Assert.Equal(HttpStatusCode.OK, remainder.Status);
        Assert.Equal(70.00m, PaymentHttp.Amount(remainder.Body));

        var fetched = await PaymentHttp.GetAsync(client, $"/api/payments/{paymentId}");
        Assert.Equal("Refunded", PaymentHttp.Status(fetched.Body));
        Assert.Equal(Hundred, PaymentHttp.RefundedAmount(fetched.Body));

        // Sınır matrisi: 30 + 30 sonrası kalan 40 → tutsuz iade 40.
        var (secondPaymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        foreach (var amount in new[] { 30.00m, 30.00m })
        {
            var response = await PaymentHttp.RefundAsync(
                client,
                secondPaymentId,
                Guid.NewGuid().ToString("D"),
                new { amount, reason = "other" });

            Assert.Equal(HttpStatusCode.OK, response.Status);
        }

        var rest = await PaymentHttp.RefundAsync(
            client,
            secondPaymentId,
            Guid.NewGuid().ToString("D"),
            body: null);

        Assert.Equal(HttpStatusCode.OK, rest.Status);
        Assert.Equal(40.00m, PaymentHttp.Amount(rest.Body));

        var secondFetched = await PaymentHttp.GetAsync(client, $"/api/payments/{secondPaymentId}");
        Assert.Equal("Refunded", PaymentHttp.Status(secondFetched.Body));
        Assert.Equal(Hundred, PaymentHttp.RefundedAmount(secondFetched.Body));

        await using var db = fixture.CreateDbContext();

        var firstStored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.Refunded, firstStored.Status);
        Assert.Equal(Hundred, firstStored.RefundedAmount);

        var secondStored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == secondPaymentId);
        Assert.Equal(PaymentStatus.Refunded, secondStored.Status);
        Assert.Equal(Hundred, secondStored.RefundedAmount);
    }

    [Fact]
    public async Task AC_4_idempotency_replay_ve_conflict()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var key = Guid.NewGuid().ToString("D");
        var request = new { amount = 30.00m, reason = "other" };

        var first = await PaymentHttp.RefundAsync(client, paymentId, key, request);

        Assert.Equal(HttpStatusCode.OK, first.Status);
        var refundId = PaymentHttp.Id(first.Body);

        var replay = await PaymentHttp.RefundAsync(client, paymentId, key, request);

        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(refundId, PaymentHttp.Id(replay.Body));

        // AC-4: aynı anahtar farklı tutar/neden → 409 idempotency.conflict.
        var amountConflict = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            key,
            new { amount = 40.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.Conflict, amountConflict.Status);
        Assert.Equal("idempotency.conflict", PaymentHttp.Code(amountConflict.Body));

        var reasonConflict = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            key,
            new { amount = 30.00m, reason = "pending_timeout" });

        Assert.Equal(HttpStatusCode.Conflict, reasonConflict.Status);
        Assert.Equal("idempotency.conflict", PaymentHttp.Code(reasonConflict.Body));

        await using var db = fixture.CreateDbContext();

        var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.PartiallyRefunded, payment.Status);
        Assert.Equal(30.00m, payment.RefundedAmount);
        Assert.Equal(1, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Single(
            PaymentOutboxReader.ForPayment(messages, paymentId),
            message => message.Type == "payment.refunded");
    }

    [Fact]
    public async Task AC_6_gecersiz_tutar_durum_ve_404()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        // AC-6 sınır: 0 ve -1 → 400 amount.invalid.
        foreach (var amount in new[] { 0m, -1m })
        {
            var invalid = await PaymentHttp.RefundAsync(
                client,
                paymentId,
                Guid.NewGuid().ToString("D"),
                new { amount, reason = "other" });

            Assert.Equal(HttpStatusCode.BadRequest, invalid.Status);
            Assert.Equal("amount.invalid", PaymentHttp.Code(invalid.Body));
        }

        // AC-6: Authorized ödemede iade → 409 payment.invalid_transition.
        var authorized = await PaymentHttp.AuthorizeAsync(
            client,
            Guid.NewGuid().ToString("D"),
            new
            {
                bookingId = Guid.NewGuid(),
                customerId = Guid.NewGuid(),
                amount = Hundred,
                currency = "EUR",
            });

        Assert.Equal(HttpStatusCode.Created, authorized.Status);
        var authorizedId = PaymentHttp.Id(authorized.Body);

        var authorizedRefund = await PaymentHttp.RefundAsync(
            client,
            authorizedId,
            Guid.NewGuid().ToString("D"),
            new { amount = Hundred, reason = "other" });

        Assert.Equal(HttpStatusCode.Conflict, authorizedRefund.Status);
        Assert.Equal("payment.invalid_transition", PaymentHttp.Code(authorizedRefund.Body));

        // AC-6: Voided ödemede iade → 409 payment.invalid_transition.
        var (voidedId, _) = await AuthorizeOnlyAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var voidResponse = await PaymentHttp.VoidAsync(client, voidedId);
        Assert.Equal(HttpStatusCode.OK, voidResponse.Status);

        var voidedRefund = await PaymentHttp.RefundAsync(
            client,
            voidedId,
            Guid.NewGuid().ToString("D"),
            new { amount = Hundred, reason = "other" });

        Assert.Equal(HttpStatusCode.Conflict, voidedRefund.Status);
        Assert.Equal("payment.invalid_transition", PaymentHttp.Code(voidedRefund.Body));

        // AC-6: bilinmeyen ödeme → 404 payment.not_found.
        var missing = await PaymentHttp.RefundAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid().ToString("D"),
            new { amount = 1.00m, reason = "other" });

        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
        Assert.Equal("payment.not_found", PaymentHttp.Code(missing.Body));

        await using var db = fixture.CreateDbContext();

        var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.Captured, payment.Status);
        Assert.Equal(0m, payment.RefundedAmount);
        Assert.Equal(0, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));
        Assert.Equal(
            0,
            PaymentOutboxReader.ForPayment(
                    await db.OutboxMessages.AsNoTracking().ToListAsync(),
                    paymentId)
                .Count(message => message.Type == "payment.refunded"));
    }

    [Fact]
    public async Task AC_6_iade_alt_sinir_ve_sifir()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            45.00m);

        // 0 reddedilir: iade tutarı pozitif olmalı (kısmi kontrolünden önce).
        var rejected = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 0m, reason = "other" });

        Assert.Equal(HttpStatusCode.BadRequest, rejected.Status);
        Assert.Equal("amount.invalid", PaymentHttp.Code(rejected.Body));

        await using var db = fixture.CreateDbContext();

        var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.Captured, payment.Status);
        Assert.Equal(0m, payment.RefundedAmount);
        Assert.Equal(0, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));
    }

    [Fact]
    public async Task AC_7_saglayici_hatasi_ve_retry()
    {
        var provider = new SwitchablePaymentProvider { RefundUnavailable = true };
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var key = Guid.NewGuid().ToString("D");
        var request = new { amount = 30.00m, reason = "other" };

        // AC-7: sağlayıcı Unavailable → 503; bakiye/durum/iade/olay değişmez.
        var failed = await PaymentHttp.RefundAsync(client, paymentId, key, request);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.Status);
        Assert.Equal("payment.unavailable", PaymentHttp.Code(failed.Body));
        Assert.Equal(1, provider.RefundCalls);

        await using (var db = fixture.CreateDbContext())
        {
            var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
            Assert.Equal(PaymentStatus.Captured, payment.Status);
            Assert.Equal(0m, payment.RefundedAmount);
            Assert.Equal(0, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.DoesNotContain(
                PaymentOutboxReader.ForPayment(messages, paymentId),
                message => message.Type == "payment.refunded");
        }

        // AC-7: aynı anahtarla retry → 200, tek iade satırı.
        provider.RefundUnavailable = false;

        var retried = await PaymentHttp.RefundAsync(client, paymentId, key, request);

        Assert.Equal(HttpStatusCode.OK, retried.Status);
        Assert.Equal(30.00m, PaymentHttp.Amount(retried.Body));
        Assert.Equal(2, provider.RefundCalls);

        await using (var db = fixture.CreateDbContext())
        {
            var payment = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
            Assert.Equal(PaymentStatus.PartiallyRefunded, payment.Status);
            Assert.Equal(30.00m, payment.RefundedAmount);
            Assert.Equal(1, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Single(
                PaymentOutboxReader.ForPayment(messages, paymentId),
                message => message.Type == "payment.refunded");
        }
    }

    [Fact]
    public async Task AC_8_olay_alanlari()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var (paymentId, _) = await AuthorizeAndCaptureAsync(
            client,
            Guid.NewGuid(),
            Guid.NewGuid(),
            Hundred);

        var first = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 30.00m, reason = "other" });

        var second = await PaymentHttp.RefundAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            new { amount = 40.00m, reason = "pending_timeout" });

        var firstRefundId = PaymentHttp.Id(first.Body);
        var secondRefundId = PaymentHttp.Id(second.Body);

        await using var db = fixture.CreateDbContext();
        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var refunded = PaymentOutboxReader.ForPayment(messages, paymentId)
            .Where(message => message.Type == "payment.refunded")
            .ToList();

        Assert.Equal(2, refunded.Count);

        var schemaPayload = RefundedSchemaPayload();
        var schemaProperties = schemaPayload.GetProperty("properties")
            .EnumerateObject()
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var message in refunded)
        {
            using var document = JsonDocument.Parse(message.Payload);
            var payload = document.RootElement.GetProperty("payload");
            var refundId = payload.GetProperty("refundId").GetGuid();

            Assert.All(PaymentHttp.Names(payload), name => Assert.Contains(name, schemaProperties));

            var expected = refundId == firstRefundId
                ? (Amount: 30.00m, Refunded: 30.00m, Remaining: 70.00m, Reason: "other")
                : (Amount: 40.00m, Refunded: 70.00m, Remaining: 30.00m, Reason: "pending_timeout");

            Assert.Equal(expected.Amount, payload.GetProperty("amount").GetProperty("amount").GetDecimal());
            Assert.Equal(expected.Refunded, payload.GetProperty("refundedAmount").GetProperty("amount").GetDecimal());
            Assert.Equal(expected.Remaining, payload.GetProperty("remainingAmount").GetProperty("amount").GetDecimal());
            Assert.Equal("EUR", payload.GetProperty("amount").GetProperty("currency").GetString());
            Assert.Equal("EUR", payload.GetProperty("refundedAmount").GetProperty("currency").GetString());
            Assert.Equal("EUR", payload.GetProperty("remainingAmount").GetProperty("currency").GetString());
            Assert.Equal(expected.Reason, payload.GetProperty("reason").GetString());
        }

        Assert.Contains(refunded, message => PaymentOutboxReader.RefundId(message.Payload) == firstRefundId);
        Assert.Contains(refunded, message => PaymentOutboxReader.RefundId(message.Payload) == secondRefundId);
    }

    [Fact]
    public void AC_8_payment_refunded_semasi_yeni_alanlari_zorunlu_kilar()
    {
        var payload = RefundedSchemaPayload();

        Assert.False(payload.GetProperty("additionalProperties").GetBoolean());

        var required = payload.GetProperty("required")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();

        Assert.Contains("amount", required);
        Assert.Contains("refundedAmount", required);
        Assert.Contains("remainingAmount", required);

        foreach (var field in new[] { "refundedAmount", "remainingAmount" })
        {
            var money = payload.GetProperty("properties").GetProperty(field);

            Assert.Equal("object", money.GetProperty("type").GetString());
            Assert.Equal(
                new[] { "amount", "currency" },
                money.GetProperty("required").EnumerateArray()
                    .Select(item => item.GetString())
                    .ToArray());
        }
    }

    private static JsonElement RefundedSchemaPayload()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Kirala.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);

        var path = Path.Combine(
            directory!.FullName,
            "docs",
            "contracts",
            "events",
            "payment-refunded.v1.json");

        using var document = JsonDocument.Parse(File.ReadAllText(path));

        return document.RootElement
            .GetProperty("properties")
            .GetProperty("payload")
            .Clone();
    }

    private static Task<(Guid PaymentId, Guid BookingId)> AuthorizeAndCaptureAsync(
        HttpClient client,
        Guid bookingId,
        Guid customerId,
        decimal amount,
        string currency = "EUR")
        => AuthorizeAndCaptureCoreAsync(client, bookingId, customerId, amount, currency, capture: true);

    private static async Task<(Guid PaymentId, Guid BookingId)> AuthorizeOnlyAsync(
        HttpClient client,
        Guid bookingId,
        Guid customerId,
        decimal amount,
        string currency = "EUR")
        => await AuthorizeAndCaptureCoreAsync(client, bookingId, customerId, amount, currency, capture: false);

    private static async Task<(Guid PaymentId, Guid BookingId)> AuthorizeAndCaptureCoreAsync(
        HttpClient client,
        Guid bookingId,
        Guid customerId,
        decimal amount,
        string currency,
        bool capture)
    {
        var authorized = await PaymentHttp.AuthorizeAsync(client, Guid.NewGuid().ToString("D"), new
        {
            bookingId,
            customerId,
            amount,
            currency,
        });

        Assert.Equal(HttpStatusCode.Created, authorized.Status);
        var paymentId = PaymentHttp.Id(authorized.Body);

        if (capture)
        {
            var captured = await PaymentHttp.CaptureAsync(client, paymentId, Guid.NewGuid().ToString("D"));
            Assert.Equal(HttpStatusCode.OK, captured.Status);
        }

        return (paymentId, bookingId);
    }
}
