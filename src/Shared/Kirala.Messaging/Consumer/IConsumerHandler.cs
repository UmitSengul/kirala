namespace Kirala.Messaging.Consumer;

/// <summary>
/// D-P4-5: teslim edilen ham gövdeyi işleyen servis kodu. Paylaşılan host ack/retry/DLQ
/// kararını verir; handler yalnız iş sonucunu bildirir ve kalıcı hata durumunda exception fırlatır.
/// </summary>
public interface IConsumerHandler
{
    Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken);
}

/// <summary>Handler'ın teslim başına sonucu.</summary>
public enum ConsumerHandlingResult
{
    /// <summary>İşlendi; mesaj ack edilir.</summary>
    Processed,

    /// <summary>Daha önce işlenmiş (inbox); işlem yapılmaz, mesaj yine ack edilir.</summary>
    Duplicate,
}
