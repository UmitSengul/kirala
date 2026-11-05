namespace Kirala.Messaging.Outbox;

/// <summary>D-P3b-6/D-P4-1: arka plan yayın işi yapılandırılabilir; test host'ları <c>Enabled=false</c> verir.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Kapalıyken <see cref="OutboxDispatcher"/> döngüye girmez; testler <c>RunOnceAsync</c>'i doğrudan çağırır.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Boş turdan sonra bekleme (saniye).</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Tek turda en fazla yayınlanacak satır sayısı.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>
    /// Tur hatasından sonraki bekleme (saniye). P3b'de Booking yok sayar (poll aralığı), Payment 1 sn
    /// kullanır; 0 değeri poll aralığına düşer.
    /// </summary>
    public int FailureBackoffSeconds { get; set; }

    /// <summary>RabbitMQ bağlantı adı; servis başına ayrı görünür (teshis kolaylığı).</summary>
    public string ConnectionName { get; set; } = "kirala-outbox";
}
