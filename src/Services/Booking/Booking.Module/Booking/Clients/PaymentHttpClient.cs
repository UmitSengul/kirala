using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Booking.Api.Auth.Client;
using Booking.Api.Booking.Ports;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// D-P5-4: Payment iç API'sinin gerçek HTTP istemcisi (minimal API, port 8080).
/// <para>
/// <c>X-Payment-Simulation</c> **hiç** gönderilmez; simülasyon başlığı yalnız testlerde
/// Booking'in istemci hattına eklenir (P5-B §5). Her authorize/capture/refund çağrısında
/// <c>Idempotency-Key</c> bulunur; void anahtar istemez.
/// </para>
/// </summary>
public sealed class PaymentHttpClient(HttpClient httpClient, ILogger<PaymentHttpClient> logger) : IPaymentGateway
{
    public const string HttpClientName = "payment";

    private const string IdempotencyHeader = "Idempotency-Key";

    public async Task<PaymentOutcome> AuthorizeAsync(
        Guid bookingId,
        Guid customerId,
        Money amount,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/payments/authorize")
        {
            Content = JsonContent.Create(new
            {
                bookingId,
                customerId,
                amount = amount.Amount,
                currency = amount.Currency,
            }),
        };
        request.Headers.TryAddWithoutValidation(IdempotencyHeader, idempotencyKey);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK)
            {
                var paymentId = await ReadIdAsync(response, cancellationToken);
                if (paymentId is { } id)
                {
                    return new PaymentOutcome.Authorized(id.ToString());
                }

                logger.LogWarning(
                    "payment.authorize yanıtı paymentId taşımıyor: booking={BookingId}",
                    bookingId);
                return new PaymentOutcome.Unavailable();
            }

            if (response.StatusCode == HttpStatusCode.PaymentRequired)
            {
                return new PaymentOutcome.Declined(await ReadCodeAsync(
                    response, "payment.declined", cancellationToken));
            }

            // 409 (idempotency.conflict) bir müşteri reddi değildir; sözleşme dışı durumdur.
            logger.LogWarning(
                "payment.authorize beklenmeyen durum: booking={BookingId} status={Status}",
                bookingId,
                (int)response.StatusCode);
            return new PaymentOutcome.Unavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("payment.authorize zaman aşımı: booking={BookingId}", bookingId);
            return new PaymentOutcome.Unavailable();
        }
        catch (ServiceTokenUnavailableException exception)
        {
            logger.LogWarning(
                exception,
                "auth.token_unavailable operation=authorize booking={BookingId}",
                bookingId);
            return new PaymentOutcome.Unavailable();
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(
                exception,
                "payment.authorize erişilemedi: booking={BookingId}",
                bookingId);
            return new PaymentOutcome.Unavailable();
        }
    }

    public async Task<CaptureOutcome> CaptureAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetPaymentId(reference, out var paymentId))
        {
            logger.LogWarning("payment.capture geçersiz referans: {Reference}", reference);
            return new CaptureOutcome.InvalidTransition();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/payments/{paymentId:D}/capture");
        request.Headers.TryAddWithoutValidation(IdempotencyHeader, idempotencyKey);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return new CaptureOutcome.Captured();
            }

            if (response.StatusCode == HttpStatusCode.PaymentRequired)
            {
                return new CaptureOutcome.Declined(await ReadCodeAsync(
                    response, "payment.declined", cancellationToken));
            }

            if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound)
            {
                return new CaptureOutcome.InvalidTransition();
            }

            LogUnexpected("capture", paymentId, response);
            return new CaptureOutcome.Unavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("payment.capture zaman aşımı: payment={PaymentId}", paymentId);
            return new CaptureOutcome.Unavailable();
        }
        catch (ServiceTokenUnavailableException exception)
        {
            logger.LogWarning(
                exception,
                "auth.token_unavailable operation=capture payment={PaymentId}",
                paymentId);
            return new CaptureOutcome.Unavailable();
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "payment.capture erişilemedi: payment={PaymentId}", paymentId);
            return new CaptureOutcome.Unavailable();
        }
    }

    public async Task<RefundOutcome> RefundAsync(
        string reference,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetPaymentId(reference, out var paymentId))
        {
            logger.LogWarning("payment.refund geçersiz referans: {Reference}", reference);
            return new RefundOutcome.InvalidTransition();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/payments/{paymentId:D}/refund")
        {
            // D-P5-3 rev 2: tutar yok → tam iade. Neden sözleşmedeki enum'dan.
            Content = JsonContent.Create(new { reason = "customer_cancelled" }),
        };
        request.Headers.TryAddWithoutValidation(IdempotencyHeader, idempotencyKey);

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                var refundId = await ReadIdAsync(response, cancellationToken);
                if (refundId is { } id)
                {
                    return new RefundOutcome.Refunded(id.ToString());
                }

                logger.LogWarning(
                    "payment.refund yanıtı refundId taşımıyor: payment={PaymentId}",
                    paymentId);
                return new RefundOutcome.Unavailable();
            }

            // 400/402/404: iade gerçekleşmedi. RefundOutcome'da ayrı NotFound/Declined yok.
            if (response.StatusCode is HttpStatusCode.BadRequest
                or HttpStatusCode.PaymentRequired
                or HttpStatusCode.NotFound)
            {
                return new RefundOutcome.InvalidTransition();
            }

            // P18 (D-P18-6): yalnız 409 `payment.invalid_transition` "zaten iade edilmiş" sayılır;
            // `refund.exceeds_amount` / `idempotency.conflict` gerçek hatadır (retry edilir).
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                var code = await ReadCodeAsync(response, string.Empty, cancellationToken);

                return code == "payment.invalid_transition"
                    ? new RefundOutcome.AlreadyRefunded()
                    : new RefundOutcome.InvalidTransition();
            }

            LogUnexpected("refund", paymentId, response);
            return new RefundOutcome.Unavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("payment.refund zaman aşımı: payment={PaymentId}", paymentId);
            return new RefundOutcome.Unavailable();
        }
        catch (ServiceTokenUnavailableException exception)
        {
            logger.LogWarning(
                exception,
                "auth.token_unavailable operation=refund payment={PaymentId}",
                paymentId);
            return new RefundOutcome.Unavailable();
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "payment.refund erişilemedi: payment={PaymentId}", paymentId);
            return new RefundOutcome.Unavailable();
        }
    }

    public async Task<VoidOutcome> VoidAsync(
        string reference,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetPaymentId(reference, out var paymentId))
        {
            logger.LogWarning("payment.void geçersiz referans: {Reference}", reference);
            return new VoidOutcome.NotFound();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/payments/{paymentId:D}/void");

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.StatusCode == HttpStatusCode.OK)
            {
                return new VoidOutcome.Voided();
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new VoidOutcome.NotFound();
            }

            if (response.StatusCode is HttpStatusCode.PaymentRequired or HttpStatusCode.Conflict)
            {
                return new VoidOutcome.InvalidTransition();
            }

            LogUnexpected("void", paymentId, response);
            return new VoidOutcome.Unavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("payment.void zaman aşımı: payment={PaymentId}", paymentId);
            return new VoidOutcome.Unavailable();
        }
        catch (ServiceTokenUnavailableException exception)
        {
            logger.LogWarning(
                exception,
                "auth.token_unavailable operation=void payment={PaymentId}",
                paymentId);
            return new VoidOutcome.Unavailable();
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "payment.void erişilemedi: payment={PaymentId}", paymentId);
            return new VoidOutcome.Unavailable();
        }
    }

    private static bool TryGetPaymentId(string reference, out Guid paymentId)
        => Guid.TryParse(reference, out paymentId);

    private static async Task<Guid?> ReadIdAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var root = await ReadJsonAsync(response, cancellationToken);

        if (root is { } json
            && json.TryGetProperty("id", out var idElement)
            && idElement.TryGetGuid(out var id))
        {
            return id;
        }

        return null;
    }

    private static async Task<string> ReadCodeAsync(
        HttpResponseMessage response,
        string fallback,
        CancellationToken cancellationToken)
    {
        var root = await ReadJsonAsync(response, cancellationToken);

        if (root is { } json
            && json.TryGetProperty("code", out var codeElement)
            && codeElement.GetString() is { Length: > 0 } code)
        {
            return code;
        }

        return fallback;
    }

    private static async Task<JsonElement?> ReadJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream, cancellationToken: cancellationToken);

            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void LogUnexpected(string operation, Guid paymentId, HttpResponseMessage response)
        => logger.LogWarning(
            "payment.{Operation} beklenmeyen durum: payment={PaymentId} status={Status}",
            operation,
            paymentId,
            (int)response.StatusCode);
}
