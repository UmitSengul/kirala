namespace Booking.Api.Reaper;

/// <summary>
/// P18 (D-P18-3/4): iade kuyruğu reaper'ı. Compose/env ile <c>Refunds__Reaper__*</c> üzerinden ezilir;
/// test host'ları <c>Enabled=false</c> verir ve <c>RunOnceAsync</c>'i doğrudan çağırır.
/// </summary>
public sealed class RefundReaperOptions
{
    public const string SectionName = "Refunds:Reaper";

    /// <summary>Kapalıyken <see cref="RefundReaperService"/> döngüye girmez.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Turlar arası bekleme (saniye).</summary>
    public int IntervalSeconds { get; set; } = 60;

    /// <summary>Tek turda en fazla işlenecek satır sayısı.</summary>
    public int BatchSize { get; set; } = 20;

    /// <summary>Bu sayıya ulaşan satır <c>failed</c> olur ve bir daha denenmez.</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>Backoff tabanı (saniye): <c>min(2^attempts × base, cap)</c>.</summary>
    public int BaseDelaySeconds { get; set; } = 30;

    /// <summary>Backoff üst sınırı (saniye).</summary>
    public int MaxDelaySeconds { get; set; } = 3600;
}
