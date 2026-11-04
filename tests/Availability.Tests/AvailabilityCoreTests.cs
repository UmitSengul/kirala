using Availability.Api.Availability;
using Availability.Tests.Infrastructure;

namespace Availability.Tests;

/// <summary>AC-1, AC-2: müsaitlik sorgusu ve çakışma nedeni.</summary>
[Collection("availability-db")]
public class AvailabilityCoreTests(AvailabilityFixture fixture)
{
    [Fact]
    public async Task AC_1_bos_aralik_musait_doner()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);

        var result = await service.CheckAvailabilityAsync(
            Guid.NewGuid().ToString(),
            new Period(AvailabilityFixture.Now, AvailabilityFixture.Now.AddHours(2)));

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Available);
        Assert.Null(result.Value.ConflictReason);
    }

    [Fact]
    public async Task AC_2_rezerve_aralikla_cakisan_sorgu_booked_doner()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var holdStart = AvailabilityFixture.Now;

        var created = await service.CreateHoldAsync(
            itemId,
            new Period(holdStart, holdStart.AddHours(2)),
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(created.IsSuccess);

        var confirmed = await service.ConfirmHoldAsync(created.Value!.Id.ToString(), "booking-1");
        Assert.True(confirmed.IsSuccess);

        // Hold'un son yarım saatiyle çakışan sorgu.
        var result = await service.CheckAvailabilityAsync(
            itemId,
            new Period(holdStart.AddMinutes(90), holdStart.AddHours(3)));

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Available);
        Assert.Equal("booked", result.Value.ConflictReason);
    }

    [Fact]
    public async Task AC_2_held_aralikla_cakisan_sorgu_held_doner()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var holdStart = AvailabilityFixture.Now;

        var created = await service.CreateHoldAsync(
            itemId,
            new Period(holdStart, holdStart.AddHours(1)),
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(created.IsSuccess);

        var result = await service.CheckAvailabilityAsync(
            itemId,
            new Period(holdStart.AddMinutes(30), holdStart.AddHours(2)));

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Available);
        Assert.Equal("held", result.Value.ConflictReason);
    }

    [Fact]
    public async Task AC_2_yan_yana_araliklar_cakismaz()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var itemId = Guid.NewGuid().ToString();
        var holdStart = AvailabilityFixture.Now;

        var created = await service.CreateHoldAsync(
            itemId,
            new Period(holdStart, holdStart.AddHours(1)),
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(created.IsSuccess);

        // [start, end): bitiş = sonraki başlangıç çakışma değildir.
        var result = await service.CheckAvailabilityAsync(
            itemId,
            new Period(holdStart.AddHours(1), holdStart.AddHours(2)));

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Available);
    }

    [Fact]
    public async Task D_P2_5_gecerli_ama_var_olmayan_item_hold_olusturur()
    {
        var time = fixture.CreateClock();
        await using var db = fixture.CreateDbContext();
        var service = new HoldService(db, time);
        var unknownItemId = Guid.NewGuid().ToString();

        var result = await service.CreateHoldAsync(
            unknownItemId,
            new Period(AvailabilityFixture.Now, AvailabilityFixture.Now.AddHours(1)),
            "customer-1",
            HoldService.DefaultTtlSeconds,
            NewKey());

        Assert.True(result.IsSuccess);
        Assert.Equal(Guid.Parse(unknownItemId), result.Value!.ItemId);
        Assert.Equal(HoldStatus.Held, result.Value.Status);
    }

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
