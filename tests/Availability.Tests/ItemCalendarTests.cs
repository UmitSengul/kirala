using Availability.Api.Availability;

namespace Availability.Tests;

/// <summary>AC-9: Europe/Berlin DST geçiş günlerinde gün sınırları (23/25 saat).</summary>
public class ItemCalendarTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Fact]
    public void AC_9_dst_baslangici_23_saat()
    {
        var date = new DateOnly(2026, 3, 29);

        var dayStart = ItemCalendar.GetLocalDayStartUtc(Berlin, date);
        var nextDayStart = ItemCalendar.GetLocalDayStartUtc(Berlin, date.AddDays(1));

        Assert.Equal(new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero), dayStart);
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 22, 0, 0, TimeSpan.Zero), nextDayStart);
        Assert.Equal(TimeSpan.FromHours(23), nextDayStart - dayStart);

        var days = ItemCalendar.GetDayStatuses(Berlin, dayStart, nextDayStart, []);

        Assert.Single(days);
        Assert.Equal(new CalendarDay(date, DayStatus.Available), days[0]);
    }

    [Fact]
    public void AC_9_dst_sonu_25_saat()
    {
        var date = new DateOnly(2026, 10, 25);

        var dayStart = ItemCalendar.GetLocalDayStartUtc(Berlin, date);
        var nextDayStart = ItemCalendar.GetLocalDayStartUtc(Berlin, date.AddDays(1));

        Assert.Equal(new DateTimeOffset(2026, 10, 24, 22, 0, 0, TimeSpan.Zero), dayStart);
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 23, 0, 0, TimeSpan.Zero), nextDayStart);
        Assert.Equal(TimeSpan.FromHours(25), nextDayStart - dayStart);

        var days = ItemCalendar.GetDayStatuses(Berlin, dayStart, nextDayStart, []);

        Assert.Single(days);
        Assert.Equal(new CalendarDay(date, DayStatus.Available), days[0]);
    }

    [Fact]
    public void AC_9_gun_durumu_held_ve_booked_olarak_hesaplanir()
    {
        var date = new DateOnly(2026, 3, 29);
        var dayStart = ItemCalendar.GetLocalDayStartUtc(Berlin, date);
        var dayEnd = ItemCalendar.GetLocalDayStartUtc(Berlin, date.AddDays(1));

        Hold[] holds =
        [
            new()
            {
                StartAt = dayStart.AddHours(10),
                EndAt = dayStart.AddHours(11),
                Status = HoldStatus.Held,
            },
            new()
            {
                StartAt = dayStart.AddHours(15),
                EndAt = dayStart.AddHours(16),
                Status = HoldStatus.Confirmed,
            },
        ];

        var days = ItemCalendar.GetDayStatuses(Berlin, dayStart, dayEnd, holds);

        Assert.Single(days);
        Assert.Equal(DayStatus.Booked, days[0].Status);
    }

    [Fact]
    public void AC_9_dst_gun_siniri_hold_ile_dogrulanir()
    {
        // 29 Mart yerel günün ilk saati: 23:00Z–00:00Z. Sınır kayarsa hold güne girmez.
        var springDate = new DateOnly(2026, 3, 29);
        var springStart = ItemCalendar.GetLocalDayStartUtc(Berlin, springDate);

        var springHold = new Hold
        {
            StartAt = springStart,
            EndAt = springStart.AddHours(1),
            Status = HoldStatus.Confirmed,
        };

        var springDays = ItemCalendar.GetDayStatuses(
            Berlin,
            springStart,
            springStart.AddHours(1),
            [springHold]);

        Assert.Single(springDays);
        Assert.Equal(new CalendarDay(springDate, DayStatus.Booked), springDays[0]);

        // 25 Ekim yerel günün son saati: 22:00Z–23:00Z (CET). Sınır kayarsa hold güne girmez.
        var autumnDate = new DateOnly(2026, 10, 25);
        var autumnEnd = ItemCalendar.GetLocalDayStartUtc(Berlin, autumnDate.AddDays(1));

        var autumnHold = new Hold
        {
            StartAt = autumnEnd.AddHours(-1),
            EndAt = autumnEnd,
            Status = HoldStatus.Confirmed,
        };

        var autumnDays = ItemCalendar.GetDayStatuses(
            Berlin,
            autumnEnd.AddHours(-1),
            autumnEnd,
            [autumnHold]);

        Assert.Single(autumnDays);
        Assert.Equal(new CalendarDay(autumnDate, DayStatus.Booked), autumnDays[0]);
    }
}
