namespace Kirala.Messaging.Outbox;

/// <summary>
/// Yayınlanacak outbox satırının servis bağımsız görünümü. <see cref="Id"/> aynı zamanda
/// olay zarfındaki <c>eventId</c>'dir; <see cref="Payload"/> DB'deki JSON metni olarak aynen taşınır.
/// </summary>
public sealed record OutboxMessage(
    Guid Id,
    string Type,
    string Payload,
    DateTimeOffset OccurredAt,
    int Attempts);
