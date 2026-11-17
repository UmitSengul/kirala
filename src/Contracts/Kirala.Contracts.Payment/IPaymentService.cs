namespace Kirala.Contracts.Payment;

/// <summary>
/// K4: Booking → Payment çağrısının süreç içi sözleşmesi. Payment HTTP yüzeyi (dış smoke için)
/// kalır; Booking artık bu arayüzü tüketir (modül sınırı derleme zamanında korunur).
/// <para>
/// Sonuçlar taşıma-nötrdür: eski <c>PaymentHttpClient</c>'ın HTTP durum kodu eşlemesi adaptörlerde
/// birebir korunur (Payment tarafında <c>PaymentServiceAdapter</c>, Booking tarafında
/// <c>InProcessPaymentGateway</c>).
/// </para>
/// <para>
/// Her çağrı tek bir <c>PaymentService</c>/DbContext scope'unda çalışır. Booking tarafında
/// <c>Payments:TimeoutSeconds</c> (varsayılan 5 sn) sınırı uygulanır; aşım <c>Unavailable</c>'dır
/// (eski HTTP zaman aşımının karşılığı, telafi aynı kalır).
/// </para>
/// </summary>
public interface IPaymentService
{
    Task<PaymentAuthorizationResult> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        decimal amount,
        string currency,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentCaptureResult> CaptureAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default);

    /// <summary>Tam iade (D-P5-3 rev 2): tutar taşınmaz; neden sözleşme enum'undan gelir.</summary>
    Task<PaymentRefundResult> RefundAsync(
        Guid paymentId,
        string reason,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<PaymentVoidResult> VoidAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default);
}

/// <summary>Authorize sonucu; <c>payment.declined</c> müşteri reddi, diğer hatalar Unavailable.</summary>
public abstract record PaymentAuthorizationResult
{
    public sealed record Authorized(Guid PaymentId) : PaymentAuthorizationResult;

    public sealed record Declined(string Code) : PaymentAuthorizationResult;

    public sealed record Unavailable : PaymentAuthorizationResult;
}

/// <summary>Capture sonucu; capture başarısızsa saga telafi eder.</summary>
public abstract record PaymentCaptureResult
{
    public sealed record Captured : PaymentCaptureResult;

    public sealed record Declined(string Code) : PaymentCaptureResult;

    public sealed record InvalidTransition : PaymentCaptureResult;

    public sealed record Unavailable : PaymentCaptureResult;
}

/// <summary>İade sonucu; <c>payment.invalid_transition</c> "zaten iade edilmiş" sayılır (D-P18-6).</summary>
public abstract record PaymentRefundResult
{
    public sealed record Refunded(Guid RefundId) : PaymentRefundResult;

    public sealed record AlreadyRefunded : PaymentRefundResult;

    public sealed record InvalidTransition : PaymentRefundResult;

    public sealed record Unavailable : PaymentRefundResult;
}

/// <summary>Void sonucu; iptal telafisinde kullanılır.</summary>
public abstract record PaymentVoidResult
{
    public sealed record Voided : PaymentVoidResult;

    public sealed record NotFound : PaymentVoidResult;

    public sealed record InvalidTransition : PaymentVoidResult;

    public sealed record Unavailable : PaymentVoidResult;
}
