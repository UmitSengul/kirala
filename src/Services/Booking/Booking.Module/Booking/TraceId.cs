using System.Diagnostics;

namespace Booking.Api.Booking;

/// <summary>
/// Olay zarfındaki <c>traceId</c>. A2 HTTP'de Activity varsa W3C trace kimliği kullanılır;
/// yoksa (test/batch) benzersiz bir kimlik üretilir.
/// </summary>
internal static class TraceId
{
    public static string New() => Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
}
