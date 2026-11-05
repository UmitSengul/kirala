namespace Booking.Api.Booking;

/// <summary>Booking oluşturma isteği (A2 HTTP'den eşler).</summary>
public sealed record CreateBookingRequest(
    Guid CustomerId,
    Guid IdempotencyKey,
    string Market,
    Guid ItemId,
    DateTimeOffset Start,
    DateTimeOffset End);

/// <summary>Oluşturma sonucu: <c>Replayed</c> true ise A2 200, değilse 201 döner (AC-1/AC-2).</summary>
public sealed record BookingCreation(Booking Booking, bool Replayed);
