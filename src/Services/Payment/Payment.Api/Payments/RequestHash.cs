using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Payment.Api.Payments;

/// <summary>
/// D-P5-5 istek özeti: <c>sha256(bookingId|customerId|amount|currency)</c>.
/// Tutar iki ondalıkla kanonikleştirilir; aynı anahtarla farklı gövde 409 üretir.
/// </summary>
public static class RequestHash
{
    public static string Authorize(Guid bookingId, Guid customerId, Money money)
    {
        var canonical = string.Join(
            '|',
            bookingId.ToString("D", CultureInfo.InvariantCulture),
            customerId.ToString("D", CultureInfo.InvariantCulture),
            money.ToCanonicalAmount(),
            money.Currency);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(hash);
    }
}
