using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Payment.Api.Data;
using Payment.Api.Providers;
using Payment.Api.Payments;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-4, AC-5: tahsilat ve idempotency; zaman aşımında durum korunur.</summary>
[Collection("payment-db")]
public class PaymentCaptureTests(PaymentFixture fixture)
{
    [Fact]
    public async Task AC_4_tahsilat_ve_idempotent()
    {
        var provider = new CountingPaymentProvider();
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var bookingId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var paymentId = await AuthorizeAsync(client, bookingId, customerId);

        var captureKey = Guid.NewGuid().ToString("D");
        var capture = await PaymentHttp.CaptureAsync(client, paymentId, captureKey);

        Assert.Equal(HttpStatusCode.OK, capture.Status);
        Assert.Equal(paymentId, PaymentHttp.Id(capture.Body));
        Assert.Equal("Captured", PaymentHttp.Status(capture.Body));
        Assert.NotNull(capture.Body.GetProperty("providerReference").GetString());
        Assert.Equal(1, provider.CaptureCalls);

        await using (var db = fixture.CreateDbContext())
        {
            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            var captured = PaymentOutboxReader.ForPayment(messages, paymentId);

            Assert.Single(captured);
            Assert.Equal("payment.captured", captured[0].Type);

            using var document = JsonDocument.Parse(captured[0].Payload);
            var root = document.RootElement;

            Assert.Equal(
                new[] { "eventId", "occurredAt", "payload", "producer", "schemaVersion", "traceId", "type" },
                PaymentHttp.Names(root));
            Assert.Equal(captured[0].Id, root.GetProperty("eventId").GetGuid());
            Assert.Equal("payment.captured", root.GetProperty("type").GetString());
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("payment", root.GetProperty("producer").GetString());
            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
            Assert.NotEqual(default, root.GetProperty("occurredAt").GetDateTimeOffset());

            var payload = root.GetProperty("payload");

            Assert.Equal(
                new[] { "amount", "bookingId", "customerId", "paymentId", "providerReference" },
                PaymentHttp.Names(payload));
            Assert.Equal(paymentId, payload.GetProperty("paymentId").GetGuid());
            Assert.Equal(bookingId, payload.GetProperty("bookingId").GetGuid());
            Assert.Equal(customerId, payload.GetProperty("customerId").GetGuid());
            Assert.Equal(
                new[] { "amount", "currency" },
                PaymentHttp.Names(payload.GetProperty("amount")));
            Assert.Equal(PaymentHttp.Amount(capture.Body), payload.GetProperty("amount").GetProperty("amount").GetDecimal());
            Assert.Equal("EUR", payload.GetProperty("amount").GetProperty("currency").GetString());
            Assert.Equal(
                capture.Body.GetProperty("providerReference").GetString(),
                payload.GetProperty("providerReference").GetString());
        }

        // AC-4: Captured ikinci capture → aynı yanıt, yeni olay yok (anahtar farklı olsa da durum idempotent).
        var replay = await PaymentHttp.CaptureAsync(client, paymentId, Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(paymentId, PaymentHttp.Id(replay.Body));
        Assert.Equal("Captured", PaymentHttp.Status(replay.Body));

        await using (var db = fixture.CreateDbContext())
        {
            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Single(PaymentOutboxReader.ForPayment(messages, paymentId));

            var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
            Assert.Equal(PaymentStatus.Captured, stored.Status);
        }
    }

    [Fact]
    public async Task AC_5_tahsilat_hatasi_durumu_bozmaz()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var paymentId = await AuthorizeAsync(client, Guid.NewGuid(), Guid.NewGuid());

        var timeout = await PaymentHttp.CaptureAsync(
            client, paymentId, Guid.NewGuid().ToString("D"), simulation: "timeout");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, timeout.Status);
        Assert.Equal("payment.unavailable", PaymentHttp.Code(timeout.Body));

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);

            Assert.Equal(PaymentStatus.Authorized, stored.Status);
            Assert.NotNull(stored.ProviderReference);

            var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
            Assert.Empty(PaymentOutboxReader.ForPayment(messages, paymentId));
        }

        // AC-5: ödeme yetkili kaldığı için yeniden denenebilir; bu kez tahsil edilir.
        var retry = await PaymentHttp.CaptureAsync(client, paymentId, Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.OK, retry.Status);
        Assert.Equal("Captured", PaymentHttp.Status(retry.Body));
    }

    [Fact]
    public async Task AC_4_outbox_ayni_transactionda()
    {
        var time = fixture.CreateClock();
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(fixture.Database.ConnectionString)
            .AddInterceptors(new OutboxInsertFailingInterceptor())
            .Options;

        await using var db = new PaymentDbContext(options);
        var service = new PaymentService(
            db,
            new SimulatedPaymentProvider(),
            time,
            NullLogger<PaymentService>.Instance);

        var authorized = await service.AuthorizeAsync(new AuthorizePaymentRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            45.00m,
            "EUR",
            Guid.NewGuid(),
            SimulationOutcome.Ok));

        Assert.True(authorized.IsSuccess);
        var paymentId = authorized.Value!.Payment.Id;

        await Assert.ThrowsAnyAsync<Exception>(
            () => service.CaptureAsync(paymentId, SimulationOutcome.Ok));

        // AC-4: outbox yazılamadıysa durum da commit edilmemeli; ödeme Authorized kalır.
        await using var verifyDb = fixture.CreateDbContext();
        var stored = await verifyDb.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);

        Assert.Equal(PaymentStatus.Authorized, stored.Status);

        var messages = await verifyDb.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Empty(PaymentOutboxReader.ForPayment(messages, paymentId));
    }

    private static async Task<Guid> AuthorizeAsync(HttpClient client, Guid bookingId, Guid customerId)
    {
        var response = await PaymentHttp.AuthorizeAsync(
            client,
            Guid.NewGuid().ToString("D"),
            new
            {
                bookingId,
                customerId,
                amount = 45.00m,
                currency = "EUR",
            });

        Assert.Equal(HttpStatusCode.Created, response.Status);
        return PaymentHttp.Id(response.Body);
    }
}
