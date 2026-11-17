namespace Availability.Api.Availability;

public enum DayStatus
{
    // Proto ile aynı sayısal değerler (DAY_STATUS_UNSPECIFIED = 0).
    Available = 1,
    Held = 2,
    Booked = 3,
}

public readonly record struct CalendarDay(DateOnly Date, DayStatus Status);

/// <summary>
/// Takvim çekirdeği: ekipmanın saat diliminde gün sınırlarını hesaplar ve
/// gün durumunu aktif hold'lardan türetir (AC-9, D-P2-3). Saf fonksiyon; I/O yok.
/// </summary>
public static class ItemCalendar
{
    /// <summary>Yerel gün başlangıcının UTC karşılığı; DST geçişlerinde gün uzunluğu değişir.</summary>
    public static DateTimeOffset GetLocalDayStartUtc(TimeZoneInfo timeZone, DateOnly date)
    {
        var localMidnight = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(localMidnight, timeZone);

        return new DateTimeOffset(utc, TimeSpan.Zero);
    }

    /// <summary>
    /// <paramref name="from"/> (dahil) – <paramref name="to"/> (hariç) aralığındaki yerel günleri döner.
    /// Gün, [yerel gün başlangıcı, sonraki yerel gün başlangıcı) aralığında aktif bir hold ile
    /// kesişiyorsa <c>Booked</c> (confirmed) ya da <c>Held</c> olur; aksi halde <c>Available</c>.
    /// </summary>
    public static IReadOnlyList<CalendarDay> GetDayStatuses(
        TimeZoneInfo timeZone,
        DateTimeOffset from,
        DateTimeOffset to,
        IEnumerable<Hold> holds)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        ArgumentNullException.ThrowIfNull(holds);

        if (to <= from)
        {
            return [];
        }

        var firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, timeZone).DateTime);
        var lastDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(to.AddTicks(-1), timeZone).DateTime);

        var activeHolds = holds
            .Where(hold => hold.Status is HoldStatus.Held or HoldStatus.Confirmed)
            .ToList();

        var days = new List<CalendarDay>();

        for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            var dayStart = GetLocalDayStartUtc(timeZone, date);
            var dayEnd = GetLocalDayStartUtc(timeZone, date.AddDays(1));

            days.Add(new CalendarDay(date, StatusFor(dayStart, dayEnd, activeHolds)));
        }

        return days;
    }

    private static DayStatus StatusFor(
        DateTimeOffset dayStart,
        DateTimeOffset dayEnd,
        IReadOnlyList<Hold> activeHolds)
    {
        var status = DayStatus.Available;

        foreach (var hold in activeHolds)
        {
            if (hold.StartAt >= dayEnd || hold.EndAt <= dayStart)
            {
                continue;
            }

            if (hold.Status == HoldStatus.Confirmed)
            {
                return DayStatus.Booked;
            }

            status = DayStatus.Held;
        }

        return status;
    }
}
