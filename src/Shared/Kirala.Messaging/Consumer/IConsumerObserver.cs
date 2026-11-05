namespace Kirala.Messaging.Consumer;

/// <summary>
/// D-P4-9: tüketici sağlık olaylarını servise bildirir. Paylaşılan host metrik isimlerini
/// bilmez; servis kendi meter'ına yazar (Search: <c>search.dlq_total</c>).
/// </summary>
public interface IConsumerObserver
{
    void OnDeadLettered(string queueName, string reason);
}

/// <summary>Metrik kaydetmeyen host'lar için varsayılan gözlemci.</summary>
public sealed class NullConsumerObserver : IConsumerObserver
{
    public void OnDeadLettered(string queueName, string reason)
    {
    }
}
