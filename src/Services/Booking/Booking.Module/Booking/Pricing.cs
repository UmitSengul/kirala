namespace Booking.Api.Booking;

/// <summary>
/// Saf fiyat fonksiyonları (D-P3-1): <c>days = max(1, ceil((end - start) / 24h))</c>,
/// <c>total = daily × days</c>. Ticks ile hesaplanır; para <c>decimal</c> kalır.
/// </summary>
public static class Pricing
{
    public static int Days(DateTimeOffset start, DateTimeOffset end)
    {
        var ticks = end.UtcTicks - start.UtcTicks;

        // Geçersiz aralık doğrulamada reddedilir; burada en az 1 gün kuralı korunur.
        if (ticks <= 0)
        {
            return 1;
        }

        return (int)((ticks + TimeSpan.TicksPerDay - 1) / TimeSpan.TicksPerDay);
    }

    public static decimal Total(decimal dailyAmount, int days) => dailyAmount * days;
}
