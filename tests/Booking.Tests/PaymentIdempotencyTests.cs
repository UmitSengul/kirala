using Booking.Api.Booking.Payments;

namespace Booking.Tests;

/// <summary>
/// P5-B §5b: deterministik idempotency anahtarları. Aynı booking aynı GUID'i üretir; authorize
/// ve refund farklı ad alanlarıdır. Biçim RFC 4122 v5'tir (sürüm 5, varyant 10xx).
/// </summary>
public sealed class PaymentIdempotencyTests
{
    [Fact]
    public void AC_13_authorize_idempotency_anahtari_deterministik()
    {
        var bookingId = Guid.NewGuid();

        var first = PaymentIdempotency.Authorize(bookingId);
        var second = PaymentIdempotency.Authorize(bookingId);

        Assert.Equal(first, second);
        Assert.NotEqual(first, PaymentIdempotency.Refund(bookingId));
        Assert.NotEqual(first, PaymentIdempotency.Authorize(Guid.NewGuid()));

        AssertRfc4122Version5(first);
    }

    [Fact]
    public void AC_15_refund_idempotency_anahtari_deterministik()
    {
        var bookingId = Guid.NewGuid();

        var first = PaymentIdempotency.Refund(bookingId);
        var second = PaymentIdempotency.Refund(bookingId);

        Assert.Equal(first, second);
        Assert.NotEqual(first, PaymentIdempotency.Authorize(bookingId));
        Assert.NotEqual(first, PaymentIdempotency.Refund(Guid.NewGuid()));

        AssertRfc4122Version5(first);
    }

    private static void AssertRfc4122Version5(Guid value)
    {
        var text = value.ToString("D");

        Assert.Equal('5', text[14]);
        Assert.Contains(text[19], new[] { '8', '9', 'a', 'b' });
    }
}
