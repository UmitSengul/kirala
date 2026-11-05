using System.Security.Cryptography;
using System.Text;

namespace Booking.Api.Booking.Payments;

/// <summary>
/// D-P5-B/5b: retry'ın ikinci yetki/iade üretmemesi için deterministik idempotency anahtarları.
/// <c>SHA-256("kirala:{kind}:{bookingId}")</c> ilk 16 baytı RFC 4122 v5 biçimine getirilir.
/// </summary>
public static class PaymentIdempotency
{
    public static Guid Authorize(Guid bookingId) => Derive("authorize", bookingId);

    public static Guid Refund(Guid bookingId) => Derive("refund", bookingId);

    private static Guid Derive(string kind, Guid bookingId)
    {
        var input = Encoding.UTF8.GetBytes($"kirala:{kind}:{bookingId:D}");
        var hash = SHA256.HashData(input);

        Span<byte> rfcBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(rfcBytes);

        // RFC 4122: sürüm 5 (SHA tabanlı isim) ve varyant 10xx.
        rfcBytes[6] = (byte)((rfcBytes[6] & 0x0F) | 0x50);
        rfcBytes[8] = (byte)((rfcBytes[8] & 0x3F) | 0x80);

        var hex = Convert.ToHexString(rfcBytes);
        var canonical = $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";

        return Guid.Parse(canonical);
    }
}
