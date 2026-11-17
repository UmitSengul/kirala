using System.Diagnostics;

namespace Payment.Api.Payments;

/// <summary>
/// Olay zarfındaki <c>traceId</c>. HTTP'de Activity varsa W3C trace kimliği kullanılır;
/// yoksa (test/batch) benzersiz bir kimlik üretilir.
/// </summary>
internal static class TraceId
{
    public static string New() => Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
}
