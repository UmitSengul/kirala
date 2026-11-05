using Booking.Api.Booking;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using BookingEntity = Booking.Api.Booking.Booking;

namespace Booking.Tests;

/// <summary>AC-12: P3a durum makinesi ve servis düzeyi geçersiz geçiş.</summary>
[Collection("booking-db")]
public class BookingStateTests(BookingFixture fixture)
{
    [Fact]
    public void AC_12_gecisler()
    {
        var allowed = new HashSet<(BookingStatus From, BookingStatus To)>
        {
            (BookingStatus.PendingPayment, BookingStatus.Confirmed),
            (BookingStatus.PendingPayment, BookingStatus.Cancelled),
            (BookingStatus.Confirmed, BookingStatus.Cancelled),
            (BookingStatus.Cancelled, BookingStatus.Cancelled),
        };

        foreach (var from in Enum.GetValues<BookingStatus>())
        {
            foreach (var to in Enum.GetValues<BookingStatus>())
            {
                var booking = new BookingEntity { Status = from };
                Assert.Equal(allowed.Contains((from, to)), booking.CanTransitionTo(to));
            }
        }
    }

    [Fact]
    public async Task AC_12_servis_gecersiz_gecis_invalid_transition()
    {
        var time = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();

        var completed = new BookingEntity
        {
            Id = Guid.NewGuid(),
            CustomerId = Guid.NewGuid(),
            ItemId = Guid.NewGuid(),
            VendorId = Guid.NewGuid(),
            Market = "DE",
            Currency = "EUR",
            DailyAmount = 45.00m,
            Days = 1,
            TotalAmount = 45.00m,
            PeriodStart = BookingFixture.Now.AddHours(1),
            PeriodEnd = BookingFixture.Now.AddHours(2),
            Status = BookingStatus.Completed,
            IdempotencyKey = Guid.NewGuid(),
            RequestHash = "completed",
            CreatedAt = BookingFixture.Now,
            UpdatedAt = BookingFixture.Now,
        };

        await using var db = fixture.CreateDbContext();
        db.Bookings.Add(completed);
        await db.SaveChangesAsync();

        var service = fixture.CreateService(db, time, catalog, availability, payment);
        var result = await service.CancelAsync(completed.Id, completed.CustomerId);

        Assert.False(result.IsSuccess);
        Assert.Equal(BookingErrors.InvalidTransition, result.Error);
    }
}
