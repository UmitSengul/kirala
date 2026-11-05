using System.Net;
using Microsoft.EntityFrameworkCore;
using Payment.Api.Payments;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-6 rev 2: Authorized → Voided; zaten Voided → 200 idempotent; Captured → 409.</summary>
[Collection("payment-db")]
public class PaymentVoidTests(PaymentFixture fixture)
{
    [Fact]
    public async Task AC_6_void_kurallari()
    {
        var provider = new CountingPaymentProvider();
        using var factory = fixture.CreateFactory(provider: provider);
        using var client = factory.CreateClient();

        var (authorizedId, _) = await AuthorizeAndCaptureAsync(client, capture: false);

        var voided = await PaymentHttp.VoidAsync(client, authorizedId);

        Assert.Equal(HttpStatusCode.OK, voided.Status);
        Assert.Equal("Voided", PaymentHttp.Status(voided.Body));
        Assert.Equal(authorizedId, PaymentHttp.Id(voided.Body));
        Assert.Equal(1, provider.VoidCalls);

        // D-P5-5 rev 2: ikinci void idempotent — 200 aynı kayıt; sağlayıcı tekrar çağrılmaz.
        var secondVoid = await PaymentHttp.VoidAsync(client, authorizedId);

        Assert.Equal(HttpStatusCode.OK, secondVoid.Status);
        Assert.Equal(authorizedId, PaymentHttp.Id(secondVoid.Body));
        Assert.Equal("Voided", PaymentHttp.Status(secondVoid.Body));
        Assert.Equal(1, provider.VoidCalls);

        // Lead bulgusu (rev 2): void edilmiş ödeme **tahsil edilemez** — 409, sağlayıcı çağrısı yok.
        var captureAfterVoid = await PaymentHttp.CaptureAsync(
            client, authorizedId, Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.Conflict, captureAfterVoid.Status);
        Assert.Equal("payment.invalid_transition", PaymentHttp.Code(captureAfterVoid.Body));
        Assert.Equal(0, provider.CaptureCalls);

        // Captured ödeme void edilemez; iade gerekir.
        var (capturedId, _) = await AuthorizeAndCaptureAsync(client, capture: true);

        var capturedVoid = await PaymentHttp.VoidAsync(client, capturedId);

        Assert.Equal(HttpStatusCode.Conflict, capturedVoid.Status);
        Assert.Equal("payment.invalid_transition", PaymentHttp.Code(capturedVoid.Body));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(
            PaymentStatus.Voided,
            (await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == authorizedId)).Status);
        Assert.Equal(
            PaymentStatus.Captured,
            (await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == capturedId)).Status);
    }

    private static async Task<(Guid PaymentId, Guid BookingId)> AuthorizeAndCaptureAsync(
        HttpClient client,
        bool capture)
    {
        var bookingId = Guid.NewGuid();

        var authorized = await PaymentHttp.AuthorizeAsync(client, Guid.NewGuid().ToString("D"), new
        {
            bookingId,
            customerId = Guid.NewGuid(),
            amount = 45.00m,
            currency = "EUR",
        });

        Assert.Equal(HttpStatusCode.Created, authorized.Status);
        var paymentId = PaymentHttp.Id(authorized.Body);

        if (capture)
        {
            var captured = await PaymentHttp.CaptureAsync(
                client, paymentId, Guid.NewGuid().ToString("D"));

            Assert.Equal(HttpStatusCode.OK, captured.Status);
        }

        return (paymentId, bookingId);
    }
}
