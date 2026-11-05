namespace Booking.Api.Outbox;

/// <summary>
/// D-P3b-2/3: outbox satırını broker'a taşıyan taşıyıcı. Yayın onaylanmadan dönmez;
/// onay yoksa <see cref="OutboxPublishException"/> fırlatır ve satır yayınlanmamış kalır.
/// </summary>
public interface IOutboxTransport
{
    /// <param name="type">Olay tipi; aynı zamanda routing key'dir.</param>
    /// <param name="payloadJson">DB'deki outbox gövdesi; yeniden serileştirilmeden aynen gönderilir.</param>
    Task PublishAsync(string type, string payloadJson, CancellationToken cancellationToken);
}
