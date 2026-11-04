using Availability.Api.Availability;
using Availability.Tests.Infrastructure;

namespace Availability.Tests;

/// <summary>AC-8 + D-P2-4 sınır matrisi.</summary>
[Collection("availability-db")]
public class ValidationTests(AvailabilityFixture fixture)
{
    public static TheoryData<TimeSpan, bool> PeriodCases => new()
    {
        { TimeSpan.Zero, false },
        { TimeSpan.FromMinutes(1), true },
        { TimeSpan.FromMinutes(8), true },
        { TimeSpan.FromDays(90), true },
        { TimeSpan.FromDays(90).Add(TimeSpan.FromSeconds(1)), false },
    };

    public static TheoryData<int, bool> TtlCases => new()
    {
        { 0, true },
        { -1, false },
        { 59, false },
        { 60, true },
        { 480, true },
        { 900, true },
        { 901, false },
    };

    public static TheoryData<int, bool> IdempotencyKeyLengthCases => new()
    {
        { 0, false },
        { 1, true },
        { 128, true },
        { 129, false },
    };

    [Theory]
    [MemberData(nameof(PeriodCases))]
    public async Task AC_8_period_sinirlari(TimeSpan duration, bool valid)
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var start = AvailabilityFixture.Now;

        var result = await service.CreateHoldAsync(
            Guid.NewGuid().ToString(),
            new Period(start, start + duration),
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey(32));

        Assert.Equal(valid, result.IsSuccess);

        if (!valid)
        {
            Assert.Equal("invalid_period", result.Error);
        }
    }

    [Theory]
    [MemberData(nameof(TtlCases))]
    public async Task AC_8_ttl_sinirlari(int ttlSeconds, bool valid)
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var start = AvailabilityFixture.Now;

        var result = await service.CreateHoldAsync(
            Guid.NewGuid().ToString(),
            new Period(start, start.AddHours(1)),
            "customer-1",
            ttlSeconds,
            NewKey(32));

        Assert.Equal(valid, result.IsSuccess);

        if (!valid)
        {
            Assert.Equal("invalid_ttl", result.Error);
            return;
        }

        var expectedTtl = ttlSeconds == 0 ? HoldService.DefaultTtlSeconds : ttlSeconds;
        Assert.Equal(start.AddSeconds(expectedTtl), result.Value!.ExpiresAt);
    }

    [Theory]
    [MemberData(nameof(IdempotencyKeyLengthCases))]
    public async Task AC_8_idempotency_anahtari_sinirlari(int keyLength, bool valid)
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var start = AvailabilityFixture.Now;

        var result = await service.CreateHoldAsync(
            Guid.NewGuid().ToString(),
            new Period(start, start.AddHours(1)),
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey(keyLength));

        Assert.Equal(valid, result.IsSuccess);

        if (!valid)
        {
            Assert.Equal("invalid_idempotency_key", result.Error);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1111-2222")]
    public async Task AC_8_gecersiz_item_id_not_found_doner(string itemId)
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var start = AvailabilityFixture.Now;
        var period = new Period(start, start.AddHours(1));

        var created = await service.CreateHoldAsync(
            itemId,
            period,
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey(32));

        Assert.False(created.IsSuccess);
        Assert.Equal("item_not_found", created.Error);

        var checkedAvailability = await service.CheckAvailabilityAsync(itemId, period);

        Assert.False(checkedAvailability.IsSuccess);
        Assert.Equal("item_not_found", checkedAvailability.Error);
    }

    /// <summary>Tam <paramref name="length"/> karakterlik, her çağrıda farklı anahtar.</summary>
    private static string NewKey(int length)
        => length == 0 ? string.Empty : (Guid.NewGuid().ToString("N") + new string('k', 160))[..length];
}
