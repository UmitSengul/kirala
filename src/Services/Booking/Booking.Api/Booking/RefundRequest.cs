using Booking.Api.Booking.Payments;

namespace Booking.Api.Booking;

/// <summary>
/// P18 (D-P18-1/2/5): iptal transaction'ında yazılan kalıcı iade niyeti. Satır bir kez oluşur
/// (<c>booking_id</c> unique); <see cref="IdempotencyKey"/> iptal başına deterministiktir ve senkron
/// iade ile reaper her denemede aynı anahtarı kullanır.
/// </summary>
public sealed class RefundRequest
{
    public Guid Id { get; set; }

    public Guid BookingId { get; set; }

    public string PaymentReference { get; set; } = string.Empty;

    /// <summary>İade tutarı booking toplamıdır (<c>decimal</c>; para <c>double</c> taşımaz).</summary>
    public decimal Amount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public RefundRequestStatus Status { get; set; }

    /// <summary>Başarısız deneme sayısı; başarılı (done) satırda değişmez.</summary>
    public int Attempts { get; set; }

    /// <summary>Payment <c>Idempotency-Key</c>'i; retry aynı anahtarı kullanır (D-P18-5).</summary>
    public Guid IdempotencyKey { get; set; }

    /// <summary>Son hatanın kısa kodu (<c>unavailable</c> / <c>invalid_transition</c>); sır taşımaz.</summary>
    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Reaper'ın ilk deneyeceği an (<c>TimeProvider</c>); başarısızlıkta backoff ile ileri gider.</summary>
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>
    /// İptal anında (<c>now</c>) yeni <c>pending</c> satır. İade tutarı booking toplamıdır; anahtar
    /// mevcut deterministik iade anahtarıdır (iptal başına tek üretim, AC-15 regresyonu korunur).
    /// </summary>
    public static RefundRequest Pending(Booking booking, string paymentReference, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        BookingId = booking.Id,
        PaymentReference = paymentReference,
        Amount = booking.TotalAmount,
        Currency = booking.Currency,
        Status = RefundRequestStatus.Pending,
        Attempts = 0,
        IdempotencyKey = PaymentIdempotency.Refund(booking.Id),
        LastError = null,
        CreatedAt = now,
        UpdatedAt = now,
        NextAttemptAt = now,
    };
}
