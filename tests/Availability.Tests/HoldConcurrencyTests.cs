using Availability.Api.Availability;
using Availability.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Availability.Tests;

/// <summary>AC-4: 50 eşzamanlı hold isteğinden yalnız biri kazanır; DB kısıtı da kanıtlanır.</summary>
[Collection("availability-db")]
public class HoldConcurrencyTests(AvailabilityFixture fixture)
{
    private const int RequestCount = 50;

    [Fact]
    public async Task AC_4_50_paralel_istek_tek_kazanan()
    {
        var time = fixture.CreateClock();
        await using var provider = fixture.BuildServiceProvider(time);

        var itemId = Guid.NewGuid().ToString();
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(2));

        var barrier = new SemaphoreSlim(0, RequestCount);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var tasks = Enumerable.Range(0, RequestCount).Select(_ => CreateHoldAsync()).ToArray();

        await ready.Task;
        barrier.Release(RequestCount);

        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.Equal(RequestCount - 1, results.Count(result => !result.IsSuccess));
        Assert.All(
            results.Where(result => !result.IsSuccess),
            result => Assert.Equal("already_exists", result.Error));

        await using var db = fixture.CreateDbContext();

        var heldCount = await db.Holds
            .AsNoTracking()
            .CountAsync(hold => hold.ItemId == Guid.Parse(itemId) && hold.Status == HoldStatus.Held);

        var totalCount = await db.Holds
            .AsNoTracking()
            .CountAsync(hold => hold.ItemId == Guid.Parse(itemId));

        Assert.Equal(1, heldCount);
        Assert.Equal(1, totalCount);

        async Task<Result<Hold>> CreateHoldAsync()
        {
            if (Interlocked.Increment(ref readyCount) == RequestCount)
            {
                ready.SetResult();
            }

            await barrier.WaitAsync();

            await using var scope = provider.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<HoldService>();

            return await service.CreateHoldAsync(
                itemId,
                period,
                "customer-1",
                HoldService.DefaultTtlSeconds,
                Guid.NewGuid().ToString("N"));
        }
    }
}
