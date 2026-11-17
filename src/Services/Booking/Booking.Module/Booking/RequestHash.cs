using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Booking.Api.Booking;

/// <summary>
/// D-P3-6 istek özeti: <c>sha256(itemId|start|end|market)</c>.
/// Zamanlar UTC'ye kanonikleştirilir, pazar trim + büyük harfe çevrilir; aynı an farklı offset'le gelse de aynı özet.
/// </summary>
public static class RequestHash
{
    public static string Compute(Guid itemId, DateTimeOffset start, DateTimeOffset end, string market)
    {
        var canonical = string.Join(
            '|',
            itemId.ToString("D", CultureInfo.InvariantCulture),
            start.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            end.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            market.Trim().ToUpperInvariant());

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash);
    }
}
