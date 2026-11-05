using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Kirala.Messaging.Outbox;
using Payment.Api.Payments;
using Payment.Api.Providers;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>D-P5-7: Payment kendi outbox'ını yayınlar; onay sonrası published_at yazılır.</summary>
[Collection("payment-db")]
public class PaymentOutboxTests(PaymentFixture fixture)
{
    [Fact]
    public async Task D_P5_7_captured_olayi_yayinlanir()
    {
        var time = fixture.CreateClock();
        var provider = new SimulatedPaymentProvider();
        var paymentId = Guid.NewGuid();

        await using (var serviceProvider = fixture.BuildServiceProvider(time, provider))
        {
            await using var scope = serviceProvider.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<PaymentService>();

            var authorized = await service.AuthorizeAsync(new AuthorizePaymentRequest(
                Guid.NewGuid(),
                Guid.NewGuid(),
                45.00m,
                "EUR",
                Guid.NewGuid(),
                SimulationOutcome.Ok));

            Assert.True(authorized.IsSuccess);

            var captured = await service.CaptureAsync(authorized.Value!.Payment.Id, SimulationOutcome.Ok);
            Assert.True(captured.IsSuccess);
            paymentId = authorized.Value.Payment.Id;
        }

        var transport = new FakeOutboxTransport();

        await using (var outboxProvider = fixture.BuildOutboxServiceProvider(time, transport))
        {
            var dispatcher = outboxProvider.GetRequiredService<OutboxDispatcher>();
            var published = await dispatcher.RunOnceAsync(CancellationToken.None);

            Assert.True(published >= 1);
            Assert.Contains(
                transport.Published,
                message => message.Type == "payment.captured"
                    && PaymentOutboxReader.PaymentId(message.Payload) == paymentId);
        }

        await using var db = fixture.CreateDbContext();
        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        var capturedMessage = Assert.Single(
            PaymentOutboxReader.ForPayment(messages, paymentId),
            message => message.Type == "payment.captured");

        Assert.NotNull(capturedMessage.PublishedAt);
    }
}
