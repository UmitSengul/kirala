using Google.Protobuf.WellKnownTypes;

namespace Availability.Api.Grpc;

/// <summary>
/// Protobuf <see cref="Timestamp"/> ile <see cref="DateTimeOffset"/> arasındaki tek dönüşüm noktası.
/// Saklama ve tel formatı UTC'dir (docs/conventions.md).
/// </summary>
public static class GrpcTime
{
    public static DateTimeOffset ToDateTimeOffset(Timestamp timestamp)
    {
        ArgumentNullException.ThrowIfNull(timestamp);

        if (timestamp.Nanos is < 0 or > 999_999_999)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timestamp),
                timestamp.Nanos,
                "Timestamp nanos must be between 0 and 999,999,999.");
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(timestamp.Seconds)
                .AddTicks(timestamp.Nanos / 100);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new ArgumentOutOfRangeException(
                nameof(timestamp),
                timestamp,
                $"Timestamp is outside the supported range: {exception.Message}");
        }
    }

    public static Timestamp ToTimestamp(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        var seconds = utc.ToUnixTimeSeconds();
        var ticks = utc.UtcTicks - DateTimeOffset.FromUnixTimeSeconds(seconds).UtcTicks;

        return new Timestamp
        {
            Seconds = seconds,
            Nanos = checked((int)(ticks * 100)),
        };
    }
}
