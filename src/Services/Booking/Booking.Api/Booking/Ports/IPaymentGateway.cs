namespace Booking.Api.Booking.Ports;

/// <summary>Authorize sonucu (D-P3-3/D-P3-4; D-P5-4 gerçek istemci).</summary>
public abstract record PaymentOutcome
{
    /// <summary>Gerçek modda <paramref name="Reference"/> Payment <c>paymentId</c>'sidir.</summary>
    public sealed record Authorized(string Reference) : PaymentOutcome;

    public sealed record Declined(string Code) : PaymentOutcome;

    public sealed record Unavailable : PaymentOutcome;
}

/// <summary>Capture sonucu (D-P5-2); capture başarısızsa saga telafi eder.</summary>
public abstract record CaptureOutcome
{
    public sealed record Captured : CaptureOutcome;

    public sealed record Declined(string Code) : CaptureOutcome;

    public sealed record InvalidTransition : CaptureOutcome;

    public sealed record Unavailable : CaptureOutcome;
}

/// <summary>İade sonucu (D-P5-3 rev 2): yalnız tam iade; tutar taşınmaz.</summary>
public abstract record RefundOutcome
{
    public sealed record Refunded(string RefundId) : RefundOutcome;

    /// <summary>
    /// D-P18-6: Payment 409 <c>payment.invalid_transition</c> döndürdü — ödeme zaten iade edilmiş
    /// sayılır. Reaper bu durumu <c>done</c> yapar; Booking'in senkron yolu davranışı değişmez.
    /// </summary>
    public sealed record AlreadyRefunded : RefundOutcome;

    public sealed record InvalidTransition : RefundOutcome;

    public sealed record Unavailable : RefundOutcome;
}

/// <summary>Void sonucu; iptal telafisinde kullanılır (D-P3-4).</summary>
public abstract record VoidOutcome
{
    public sealed record Voided : VoidOutcome;

    public sealed record NotFound : VoidOutcome;

    public sealed record InvalidTransition : VoidOutcome;

    public sealed record Unavailable : VoidOutcome;
}

public interface IPaymentGateway
{
    Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    /// <summary>D-P5-2: yetkilendirilmiş ödemeyi tahsil eder; anahtar durumla idempotenttir.</summary>
    Task<CaptureOutcome> CaptureAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    /// <summary>D-P5-3 rev 2: tam iade; tutar yok. Anahtar deterministiktir.</summary>
    Task<RefundOutcome> RefundAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<VoidOutcome> VoidAsync(string reference, CancellationToken cancellationToken = default);
}
