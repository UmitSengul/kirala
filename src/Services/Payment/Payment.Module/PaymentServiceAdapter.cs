using Kirala.Contracts.Payment;
using Microsoft.Extensions.Logging;
using Payment.Api.Payments;
using Payment.Api.Providers;

namespace Payment.Api;

/// <summary>
/// K4: <see cref="IPaymentService"/>'in gerçek implementasyonu; durum makinesi ve outbox
/// <see cref="PaymentService"/> içinde kalır. Bu adaptör yalnız <see cref="Result{T}"/> hata
/// kodlarını taşıma-nötr sözleşme sonuçlarına çevirir; eşleme eski <c>PaymentHttpClient</c>'ın
/// HTTP durum kodu eşlemesiyle birebirdir.
/// <para>
/// Booking'den simülasyon başlığı gelmez: üretim yolu her zaman <see cref="SimulationOutcome.Ok"/>.
/// Testler sağlayıcıyı (<c>IPaymentProvider</c>) DI'dan değiştirir.
/// </para>
/// </summary>
public sealed class PaymentServiceAdapter(
    PaymentService payments,
    ILogger<PaymentServiceAdapter> logger) : IPaymentService
{
    public async Task<PaymentAuthorizationResult> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        decimal amount,
        string currency,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(idempotencyKey, out var parsedKey))
        {
            logger.LogWarning("payment.authorize geçersiz idempotency anahtarı: booking={BookingId}", bookingId);
            return new PaymentAuthorizationResult.Unavailable();
        }

        var result = await payments.AuthorizeAsync(
            new AuthorizePaymentRequest(
                bookingId,
                customerId,
                amount,
                currency,
                parsedKey,
                SimulationOutcome.Ok),
            cancellationToken);

        if (result.IsSuccess)
        {
            return new PaymentAuthorizationResult.Authorized(result.Value!.Payment.Id);
        }

        return result.Error switch
        {
            PaymentErrors.PaymentDeclined => new PaymentAuthorizationResult.Declined(PaymentErrors.PaymentDeclined),
            // Eski HTTP istemcisi 402 dışındaki her durumu Unavailable'a çeviriyordu.
            _ => new PaymentAuthorizationResult.Unavailable(),
        };
    }

    public async Task<PaymentCaptureResult> CaptureAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var result = await payments.CaptureAsync(paymentId, SimulationOutcome.Ok, cancellationToken);

        if (result.IsSuccess)
        {
            return new PaymentCaptureResult.Captured();
        }

        return result.Error switch
        {
            PaymentErrors.PaymentDeclined => new PaymentCaptureResult.Declined(PaymentErrors.PaymentDeclined),
            // Eski HTTP eşlemesi: 409/404 → InvalidTransition.
            PaymentErrors.PaymentNotFound or PaymentErrors.InvalidTransition =>
                new PaymentCaptureResult.InvalidTransition(),
            _ => new PaymentCaptureResult.Unavailable(),
        };
    }

    public async Task<PaymentRefundResult> RefundAsync(
        Guid paymentId,
        string reason,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(idempotencyKey, out var parsedKey))
        {
            logger.LogWarning("payment.refund geçersiz idempotency anahtarı: payment={PaymentId}", paymentId);
            return new PaymentRefundResult.InvalidTransition();
        }

        var result = await payments.RefundAsync(
            paymentId,
            new RefundRequest(Amount: null, reason),
            parsedKey,
            cancellationToken);

        if (result.IsSuccess)
        {
            return new PaymentRefundResult.Refunded(result.Value!.Id);
        }

        return result.Error switch
        {
            // P18 (D-P18-6): yalnız invalid_transition "zaten iade edilmiş" sayılır.
            PaymentErrors.InvalidTransition => new PaymentRefundResult.AlreadyRefunded(),
            // Eski HTTP eşlemesi: 400/402/404 ve 409 (invalid_transition dışı) → InvalidTransition.
            PaymentErrors.RequestInvalid
                or PaymentErrors.AmountInvalid
                or PaymentErrors.CurrencyUnsupported
                or PaymentErrors.PaymentNotFound
                or PaymentErrors.PaymentDeclined
                or PaymentErrors.RefundExceedsAmount
                or PaymentErrors.RefundPartialNotAllowed
                or PaymentErrors.IdempotencyConflict => new PaymentRefundResult.InvalidTransition(),
            _ => new PaymentRefundResult.Unavailable(),
        };
    }

    public async Task<PaymentVoidResult> VoidAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var result = await payments.VoidAsync(paymentId, cancellationToken);

        if (result.IsSuccess)
        {
            return new PaymentVoidResult.Voided();
        }

        return result.Error switch
        {
            PaymentErrors.PaymentNotFound => new PaymentVoidResult.NotFound(),
            PaymentErrors.PaymentDeclined or PaymentErrors.InvalidTransition =>
                new PaymentVoidResult.InvalidTransition(),
            _ => new PaymentVoidResult.Unavailable(),
        };
    }
}
