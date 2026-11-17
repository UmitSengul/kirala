using Settlement.Api.Domain;

namespace Settlement.Api.Events;

/// <summary>
/// AC-6: satış ve iade olaylarının geçerlilik kuralları. Geçersiz olay satır yazmaz; fırlatılan
/// hata paylaşılan tüketicide yeniden denenir ve <c>MaxAttempts</c> sonunda DLQ'ya düşer
/// (D-P26-9: sessiz yutma yok).
/// </summary>
public static class SettlementEventValidation
{
    public const int SchemaVersion = 1;

    public static void ValidateBookingConfirmed(BookingConfirmedEnvelope envelope)
    {
        ValidateEnvelope(
            envelope.EventId,
            envelope.Type,
            envelope.SchemaVersion,
            envelope.OccurredAt,
            envelope.Producer,
            "booking.confirmed",
            "booking");

        var payload = envelope.Payload
            ?? throw Invalid("booking.confirmed payload yok.");

        if (payload.BookingId == Guid.Empty)
        {
            throw Invalid("bookingId boş.");
        }

        if (payload.ItemId == Guid.Empty)
        {
            throw Invalid("itemId boş.");
        }

        if (payload.VendorId == Guid.Empty)
        {
            throw Invalid("vendorId boş.");
        }

        if (string.IsNullOrWhiteSpace(payload.MarketId))
        {
            throw Invalid("marketId boş.");
        }

        var total = payload.Total ?? throw Invalid("total yok.");

        if (total.Amount <= 0m)
        {
            throw Invalid($"gross pozitif olmalı; gelen {total.Amount}.");
        }

        if (!SettlementValues.IsSupportedCurrency(total.Currency))
        {
            throw Invalid($"desteklenmeyen para birimi '{total.Currency}'.");
        }
    }

    public static void ValidatePaymentRefunded(PaymentRefundedEnvelope envelope)
    {
        ValidateEnvelope(
            envelope.EventId,
            envelope.Type,
            envelope.SchemaVersion,
            envelope.OccurredAt,
            envelope.Producer,
            "payment.refunded",
            "payment");

        var payload = envelope.Payload
            ?? throw Invalid("payment.refunded payload yok.");

        if (payload.BookingId == Guid.Empty)
        {
            throw Invalid("bookingId boş.");
        }

        if (payload.RefundId == Guid.Empty)
        {
            throw Invalid("refundId boş.");
        }

        var amount = payload.Amount ?? throw Invalid("amount yok.");

        if (amount.Amount <= 0m)
        {
            throw Invalid($"iade tutarı pozitif olmalı; gelen {amount.Amount}.");
        }

        if (!SettlementValues.IsSupportedCurrency(amount.Currency))
        {
            throw Invalid($"desteklenmeyen para birimi '{amount.Currency}'.");
        }

        if (payload.RefundedAmount is null || payload.RemainingAmount is null)
        {
            throw Invalid("refundedAmount/remainingAmount yok.");
        }
    }

    private static void ValidateEnvelope(
        Guid eventId,
        string? type,
        int schemaVersion,
        DateTimeOffset occurredAt,
        string? producer,
        string expectedType,
        string expectedProducer)
    {
        if (eventId == Guid.Empty)
        {
            throw Invalid("eventId boş.");
        }

        if (!string.Equals(type, expectedType, StringComparison.Ordinal))
        {
            throw Invalid($"type '{expectedType}' değil: '{type}'.");
        }

        if (schemaVersion != SchemaVersion)
        {
            throw Invalid($"schemaVersion {SchemaVersion} değil: {schemaVersion}.");
        }

        if (occurredAt == default)
        {
            throw Invalid("occurredAt yok.");
        }

        if (!string.Equals(producer, expectedProducer, StringComparison.Ordinal))
        {
            throw Invalid($"producer '{expectedProducer}' değil: '{producer}'.");
        }
    }

    private static InvalidOperationException Invalid(string detail)
        => new($"settlement.event.invalid: {detail}");
}
