using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payment.Api.Payments;
using Payment.Api.Providers;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>AC-12: 20 eşzamanlı aynı anahtar, ayrı DI scope → tek ödeme, tek sağlayıcı çağrısı.</summary>
[Collection("payment-db")]
public class PaymentConcurrencyTests(PaymentFixture fixture)
{
    private const int RequestCount = 20;

    /// <summary>
    /// AC-5: 100'lük ödemeye paralel 60+60 → tam biri 200, diğeri 409 refund.exceeds_amount;
    /// tek iade satırı, RefundedAmount=60 (kayıp güncelleme yok).
    /// </summary>
    [Fact]
    public async Task AC_5_paralel_60_60_tek_kazanir()
    {
        var time = fixture.CreateClock();
        var provider = new SimulatedPaymentProvider();

        await using var serviceProvider = fixture.BuildServiceProvider(time, provider);

        Guid paymentId;

        await using (var scope = serviceProvider.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<PaymentService>();

            var authorized = await service.AuthorizeAsync(new AuthorizePaymentRequest(
                Guid.NewGuid(),
                Guid.NewGuid(),
                100.00m,
                "EUR",
                Guid.NewGuid(),
                SimulationOutcome.Ok));

            Assert.True(authorized.IsSuccess);
            paymentId = authorized.Value!.Payment.Id;

            var captured = await service.CaptureAsync(paymentId, SimulationOutcome.Ok);
            Assert.True(captured.IsSuccess);
        }

        var barrier = new SemaphoreSlim(0, 2);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var tasks = Enumerable.Range(0, 2).Select(RefundAsync).ToArray();

        await ready.Task;
        barrier.Release(2);

        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.Equal(
            1,
            results.Count(result => !result.IsSuccess && result.Error == PaymentErrors.RefundExceedsAmount));

        await using var db = fixture.CreateDbContext();

        var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.PartiallyRefunded, stored.Status);
        Assert.Equal(60.00m, stored.RefundedAmount);
        Assert.Equal(1, await db.Refunds.CountAsync(candidate => candidate.PaymentId == paymentId));

        var messages = await db.OutboxMessages.AsNoTracking().ToListAsync();
        Assert.Single(
            PaymentOutboxReader.ForPayment(messages, paymentId),
            message => message.Type == "payment.refunded");

        async Task<Result<Refund>> RefundAsync(int index)
        {
            if (Interlocked.Increment(ref readyCount) == 2)
            {
                ready.SetResult();
            }

            await barrier.WaitAsync();

            await using var scope = serviceProvider.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<PaymentService>();

            return await service.RefundAsync(
                paymentId,
                new RefundRequest(60.00m, "other"),
                Guid.NewGuid());
        }
    }

    [Fact]
    public async Task AC_12_20_paralel_tek_odeme()
    {
        var time = fixture.CreateClock();
        var provider = new CountingPaymentProvider();
        var bookingId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        var request = new AuthorizePaymentRequest(
            bookingId,
            customerId,
            45.00m,
            "EUR",
            Guid.NewGuid(),
            SimulationOutcome.Ok);

        await using var serviceProvider = fixture.BuildServiceProvider(time, provider);

        var barrier = new SemaphoreSlim(0, RequestCount);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var tasks = Enumerable.Range(0, RequestCount).Select(_ => AuthorizeAsync()).ToArray();

        await ready.Task;
        barrier.Release(RequestCount);

        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.True(result.IsSuccess));

        var ids = results.Select(result => result.Value!.Payment.Id).Distinct().ToArray();
        Assert.Single(ids);

        var paymentId = ids[0];

        await using var db = fixture.CreateDbContext();

        Assert.Equal(1, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == request.IdempotencyKey));

        var stored = await db.Payments.AsNoTracking().SingleAsync(candidate => candidate.Id == paymentId);
        Assert.Equal(PaymentStatus.Authorized, stored.Status);
        Assert.Equal(1, provider.AuthorizeCalls);

        async Task<Result<PaymentCreation>> AuthorizeAsync()
        {
            if (Interlocked.Increment(ref readyCount) == RequestCount)
            {
                ready.SetResult();
            }

            await barrier.WaitAsync();

            await using var scope = serviceProvider.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<PaymentService>();

            return await service.AuthorizeAsync(request);
        }
    }
}
