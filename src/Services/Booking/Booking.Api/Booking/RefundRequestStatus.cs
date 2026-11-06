namespace Booking.Api.Booking;

/// <summary>P18: iade kuyruğu satırı durumu; DB'de <c>pending|done|failed</c> metni olarak tutulur.</summary>
public enum RefundRequestStatus
{
    Pending,
    Done,
    Failed,
}
