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
