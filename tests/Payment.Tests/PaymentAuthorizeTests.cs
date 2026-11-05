using System.Net;
using Microsoft.EntityFrameworkCore;
using Payment.Api.Payments;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-1, AC-2, AC-3: yetkilendirme, idempotency ve sağlayıcı reddi.</summary>
[Collection("payment-db")]
public class PaymentAuthorizeTests(PaymentFixture fixture)
{
    [Fact]
    public async Task AC_1_yetki_ve_idempotent_replay()
    {
        var provider = new CountingPaymentProvider();
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var bookingId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("D");
        var body = new
        {
            bookingId,
            customerId,
            amount = 45.00m,
            currency = "EUR",
        };

        var first = await PaymentHttp.AuthorizeAsync(client, key, body);

        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.Equal("Authorized", PaymentHttp.Status(first.Body));
        Assert.Equal(45.00m, PaymentHttp.Amount(first.Body));
        Assert.Equal("EUR", PaymentHttp.Currency(first.Body));
        Assert.Equal(1, provider.AuthorizeCalls);

        var paymentId = PaymentHttp.Id(first.Body);

        // AC-1: aynı anahtar + aynı gövde → 200, aynı id, ikinci sağlayıcı çağrısı yok.
        var replay = await PaymentHttp.AuthorizeAsync(client, key, body);

        Assert.Equal(HttpStatusCode.OK, replay.Status);
        Assert.Equal(paymentId, PaymentHttp.Id(replay.Body));
        Assert.Equal("Authorized", PaymentHttp.Status(replay.Body));
        Assert.Equal(1, provider.AuthorizeCalls);

        await using var db = fixture.CreateDbContext();

        Assert.Equal(1, await db.Payments.CountAsync(candidate => candidate.BookingId == bookingId));

        var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);

        Assert.Equal(PaymentStatus.Authorized, stored.Status);
        Assert.Equal(customerId, stored.CustomerId);
        Assert.Equal(45.00m, stored.Amount);
        Assert.Equal("EUR", stored.Currency);
        Assert.NotNull(stored.ProviderReference);
        Assert.False(string.IsNullOrWhiteSpace(stored.RequestHash));
    }

    [Fact]
    public async Task AC_2_ayni_anahtar_farkli_govde_409()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var bookingId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("D");

        var first = await PaymentHttp.AuthorizeAsync(client, key, new
        {
            bookingId,
            customerId,
            amount = 45.00m,
            currency = "EUR",
        });

        Assert.Equal(HttpStatusCode.Created, first.Status);
        var paymentId = PaymentHttp.Id(first.Body);

        var conflict = await PaymentHttp.AuthorizeAsync(client, key, new
        {
            bookingId,
            customerId,
            amount = 46.00m,
            currency = "EUR",
        });

        Assert.Equal(HttpStatusCode.Conflict, conflict.Status);
        Assert.Equal("idempotency.conflict", PaymentHttp.Code(conflict.Body));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(1, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == Guid.Parse(key)));
        Assert.Equal(
            paymentId,
            await db.Payments
                .Where(candidate => candidate.IdempotencyKey == Guid.Parse(key))
                .Select(candidate => candidate.Id)
                .SingleAsync());
    }

    [Fact]
    public async Task AC_3_saglayici_reddi_declined()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var bookingId = Guid.NewGuid();
        var key = Guid.NewGuid();
        var body = new
        {
            bookingId,
            customerId = Guid.NewGuid(),
            amount = 45.00m,
            currency = "EUR",
        };

        var response = await PaymentHttp.AuthorizeAsync(
            client, key.ToString("D"), body, simulation: "decline");

        Assert.Equal(HttpStatusCode.PaymentRequired, response.Status);
        Assert.Equal("payment.declined", PaymentHttp.Code(response.Body));

        await using var db = fixture.CreateDbContext();

        var stored = await db.Payments
            .AsNoTracking()
            .SingleAsync(candidate => candidate.IdempotencyKey == key);

        Assert.Equal(PaymentStatus.Declined, stored.Status);
        Assert.Null(stored.ProviderReference);

        // AC-3: reddedilen ödeme için outbox olayı yok.
        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Empty(PaymentOutboxReader.ForPayment(messages, stored.Id));
    }
}
