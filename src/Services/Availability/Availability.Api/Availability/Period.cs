namespace Availability.Api.Availability;

/// <summary>
/// UTC cinsinden yarı açık zaman aralığı <c>[Start, End)</c>.
/// Sınırlar D-P2-4: <c>End &gt; Start</c>, süre en fazla 90 gün.
/// </summary>
public readonly record struct Period(DateTimeOffset Start, DateTimeOffset End)
{
    public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(90);

    /// <summary>Sınırları doğrular; geçersizse hata kodu döner (D-P2-4).</summary>
    public bool TryValidate(out string error)
    {
        error = string.Empty;

        // Depolama UTC (docs/conventions.md); offset'li girdi kabul edilmez.
        if (Start.Offset != TimeSpan.Zero || End.Offset != TimeSpan.Zero)
        {
            error = "invalid_period";
            return false;
        }

        if (End <= Start)
        {
            error = "invalid_period";
            return false;
        }

        if (End - Start > MaxDuration)
        {
            error = "invalid_period";
            return false;
        }

        return true;
    }
}
