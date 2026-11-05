namespace Booking.Api.Reaper;

/// <summary>D-P3b-6: reaper arka plan işi yapılandırılabilir; test host'ları <c>Enabled=false</c> verir.</summary>
public sealed class ReaperOptions
{
    public const string SectionName = "Reaper";

    /// <summary>Kapalıyken <see cref="PendingBookingReaperService"/> döngüye girmez; testler <c>RunOnceAsync</c>'i doğrudan çağırır.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Turlar arası bekleme (saniye).</summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>Bu süreden daha eski <c>PendingPayment</c> kayıtları toplanır; tam sınır dokunulmaz (AC-5).</summary>
    public int PendingTimeoutMinutes { get; set; } = 10;

    /// <summary>Tek turda en fazla işlenecek kayıt sayısı.</summary>
    public int BatchSize { get; set; } = 50;
}
