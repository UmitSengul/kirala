using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Tests;

/// <summary>AC-4: 20 eşzamanlı istek, aynı anahtar → tek booking, tek hold, hepsi aynı id.</summary>
[Collection("booking-db")]
public class BookingConcurrencyTests(BookingFixture fixture)
{
    private const int RequestCount = 20;

    [Fact]
    public async Task AC_4_20_paralel_ayni_anahtar_tek_booking()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var request = new CreateBookingRequest(
            customerId, Guid.NewGuid(), "DE", itemId, start, start.AddHours(2));

        // Idempotency lookup'ından sonra hepsi catalog çağrısında buluşur; hiçbiri diğerinden
        // önce tx1'e geçemez. Böylece unique index'in yarışı çözdüğü gerçekten sınanır.
        var gateReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateCount = 0;

        catalog.Gate = async () =>
        {
            if (Interlocked.Increment(ref gateCount) == RequestCount)
            {
                gateReady.SetResult();
            }

            await gateReady.Task;
        };

        await using var provider = fixture.BuildServiceProvider(time, catalog, availability, payment);

        var barrier = new SemaphoreSlim(0, RequestCount);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readyCount = 0;

        var tasks = Enumerable.Range(0, RequestCount).Select(_ => CreateAsync()).ToArray();

        await ready.Task;
        barrier.Release(RequestCount);

        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.True(result.IsSuccess));

        var ids = results.Select(result => result.Value!.Booking.Id).Distinct().ToArray();
        Assert.Single(ids);

        var bookingId = ids[0];

        // Replay, ilk istek hâlâ dış çağrılardayken PendingPayment dönebilir (D-P3-6).
        Assert.All(results, result => Assert.True(
            result.Value!.Booking.Status is BookingStatus.PendingPayment or BookingStatus.Confirmed));

        await using var db = fixture.CreateDbContext();

        Assert.Equal(
            1,
            await db.Bookings.CountAsync(candidate => candidate.CustomerId == customerId));
        Assert.Equal(
            1,
            await db.Bookings.CountAsync(candidate => candidate.Id == bookingId));

        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);
        Assert.Equal(BookingStatus.Confirmed, stored.Status);

        Assert.Equal(1, availability.ActiveHoldCount(itemId));
        Assert.Equal(1, availability.CreateHoldCalls);
        Assert.Equal(1, payment.AuthorizeCalls);

        async Task<Result<BookingCreation>> CreateAsync()
        {
            if (Interlocked.Increment(ref readyCount) == RequestCount)
            {
                ready.SetResult();
            }

            await barrier.WaitAsync();

            await using var scope = provider.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<BookingService>();

            return await service.CreateAsync(request);
        }
    }
}
