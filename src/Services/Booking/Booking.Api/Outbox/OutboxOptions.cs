namespace Booking.Api.Outbox;

/// <summary>D-P3b-6: arka plan yayın işi yapılandırılabilir; test host'ları <c>Enabled=false</c> verir.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Kapalıyken <see cref="OutboxDispatcher"/> döngüye girmez; testler <c>RunOnceAsync</c>'i doğrudan çağırır.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Boş turdan sonra bekleme (saniye).</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Tek turda en fazla yayınlanacak satır sayısı.</summary>
    public int BatchSize { get; set; } = 20;
}
