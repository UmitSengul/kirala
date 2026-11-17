using Booking.Api.Booking.Ports;
using Kirala.Contracts.Payment;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// K4: Payment süreç içi. Singleton'dır ve her çağrıda kendi DI scope'unu açar (çağrı başına
/// Payment DbContext; eski HTTP çağrısının bağlantı semantiğinin karşılığı).
/// <para>
/// <c>Payments:TimeoutSeconds</c> (varsayılan 5) her çağrıya uygulanır; aşım
/// <see cref="PaymentOutcome.Unavailable"/>'a düşer — eski 5 sn HTTP zaman aşımının ve telafi
/// yolunun birebir karşılığı. Beklenmeyen istisna da Unavailable'dır (eski ağ hatası eşlemesi).
/// </para>
/// <para>
/// Eşleme eski <c>PaymentHttpClient</c> ile birebir: durum kodları yerine sözleşme sonuçları.
/// </para>
/// </summary>
public sealed class InProcessPaymentGateway(
    IServiceScopeFactory scopeFactory,
    TimeSpan timeout,
    ILogger<InProcessPaymentGateway> logger) : IPaymentGateway
{
    public async Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(
            "Authorize",
            async (service, token) => Map(await service.AuthorizeAsync(
                bookingId,
                customerId,
                amount.Amount,
                amount.Currency,
                idempotencyKey,
                token)),
            new PaymentOutcome.Unavailable(),
            cancellationToken);
    }

    public async Task<CaptureOutcome> CaptureAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(reference, out var paymentId))
        {
            logger.LogWarning("payment.capture geçersiz referans: {Reference}", reference);
            return new CaptureOutcome.InvalidTransition();
        }

        return await ExecuteAsync(
            "Capture",
            async (service, token) => Map(await service.CaptureAsync(paymentId, token)),
            new CaptureOutcome.Unavailable(),
            cancellationToken);
    }

    public async Task<RefundOutcome> RefundAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(reference, out var paymentId))
        {
            logger.LogWarning("payment.refund geçersiz referans: {Reference}", reference);
            return new RefundOutcome.InvalidTransition();
        }

        return await ExecuteAsync(
            "Refund",
            async (service, token) => Map(await service.RefundAsync(
                paymentId,
                "customer_cancelled",
                idempotencyKey,
                token)),
            new RefundOutcome.Unavailable(),
            cancellationToken);
    }

    public async Task<VoidOutcome> VoidAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(reference, out var paymentId))
        {
            logger.LogWarning("payment.void geçersiz referans: {Reference}", reference);
            return new VoidOutcome.NotFound();
        }

        return await ExecuteAsync(
            "Void",
            async (service, token) => Map(await service.VoidAsync(paymentId, token)),
            new VoidOutcome.Unavailable(),
            cancellationToken);
    }

    private async Task<T> ExecuteAsync<T>(
        string call,
        Func<IPaymentService, CancellationToken, Task<T>> action,
        T unavailable,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IPaymentService>();

            return await action(service, timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Payments:TimeoutSeconds aşımı (eski HTTP istemcisinin zaman aşımı eşlemesi).
            logger.LogWarning("payment.{Call} zaman aşımı ({Timeout})", call, timeout);
            return unavailable;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "payment.{Call} süreç içi çağrı başarısız", call);
            return unavailable;
        }
    }

    private static PaymentOutcome Map(PaymentAuthorizationResult result) => result switch
    {
        PaymentAuthorizationResult.Authorized authorized =>
            new PaymentOutcome.Authorized(authorized.PaymentId.ToString()),
        PaymentAuthorizationResult.Declined declined => new PaymentOutcome.Declined(declined.Code),
        _ => new PaymentOutcome.Unavailable(),
    };

    private static CaptureOutcome Map(PaymentCaptureResult result) => result switch
    {
        PaymentCaptureResult.Captured => new CaptureOutcome.Captured(),
        PaymentCaptureResult.Declined declined => new CaptureOutcome.Declined(declined.Code),
        PaymentCaptureResult.InvalidTransition => new CaptureOutcome.InvalidTransition(),
        _ => new CaptureOutcome.Unavailable(),
    };

    private static RefundOutcome Map(PaymentRefundResult result) => result switch
    {
        PaymentRefundResult.Refunded refunded => new RefundOutcome.Refunded(refunded.RefundId.ToString()),
        PaymentRefundResult.AlreadyRefunded => new RefundOutcome.AlreadyRefunded(),
        PaymentRefundResult.InvalidTransition => new RefundOutcome.InvalidTransition(),
        _ => new RefundOutcome.Unavailable(),
    };

    private static VoidOutcome Map(PaymentVoidResult result) => result switch
    {
        PaymentVoidResult.Voided => new VoidOutcome.Voided(),
        PaymentVoidResult.NotFound => new VoidOutcome.NotFound(),
        PaymentVoidResult.InvalidTransition => new VoidOutcome.InvalidTransition(),
        _ => new VoidOutcome.Unavailable(),
    };
}
