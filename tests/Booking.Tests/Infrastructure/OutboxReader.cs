using System.Text.Json;
using Booking.Api.Booking;

namespace Booking.Tests.Infrastructure;

/// <summary>Outbox/event zarfı testte okunurken booking kimliğine göre filtreleme yardımcısı.</summary>
public static class OutboxReader
{
    public static Guid BookingId(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement
            .GetProperty("payload")
            .GetProperty("bookingId")
            .GetGuid();
    }

    public static OutboxMessage? FindFor(IEnumerable<OutboxMessage> messages, Guid bookingId)
        => messages.SingleOrDefault(message => BookingId(message.Payload) == bookingId);
}
