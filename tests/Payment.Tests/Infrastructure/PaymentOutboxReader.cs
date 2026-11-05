using System.Text.Json;
using Payment.Api.Payments;

namespace Payment.Tests.Infrastructure;

/// <summary>Outbox gövdesinden paymentId/refundId okuyan yardımcı.</summary>
public static class PaymentOutboxReader
{
    public static Guid? PaymentId(string payload)
    {
        using var document = JsonDocument.Parse(payload);

        return document.RootElement.TryGetProperty("payload", out var body)
            && body.TryGetProperty("paymentId", out var paymentId)
            ? paymentId.GetGuid()
            : null;
    }

    public static Guid? RefundId(string payload)
    {
        using var document = JsonDocument.Parse(payload);

        return document.RootElement.TryGetProperty("payload", out var body)
            && body.TryGetProperty("refundId", out var refundId)
            ? refundId.GetGuid()
            : null;
    }

    public static IReadOnlyList<OutboxMessage> ForPayment(
        IEnumerable<OutboxMessage> messages,
        Guid paymentId)
        => messages
            .Where(message => PaymentId(message.Payload) == paymentId)
            .ToList();
}
