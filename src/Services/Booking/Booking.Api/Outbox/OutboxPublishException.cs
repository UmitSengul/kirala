namespace Booking.Api.Outbox;

/// <summary>
/// Yayın onaylanmadı (nack, confirm timeout, bağlantı hatası). Dispatcher turu durdurur;
/// satır <c>published_at</c> null kalır ve sonraki turda yeniden denenir (D-P3b-3).
/// </summary>
public sealed class OutboxPublishException : Exception
{
    public OutboxPublishException(string message)
        : base(message)
    {
    }

    public OutboxPublishException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
