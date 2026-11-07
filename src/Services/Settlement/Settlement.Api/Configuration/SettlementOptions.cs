using Microsoft.Extensions.Configuration;

namespace Settlement.Api.Configuration;

/// <summary>
/// P20-B (D-P26-3/4/7): Settlement'in tüm operasyonel ayarları <c>Settlement__*</c> altında.
/// Komisyon oranı pazar bazlıdır; bilinmeyen pazar varsayılan oranı kullanır. Oranlar satış anında
/// <c>bookings.commission_rate</c> alanına snapshot'lanır, sonradan config değişse geçmiş değişmez.
/// </summary>
public sealed class SettlementOptions
{
    public const string SectionName = "Settlement";

    public const decimal DefaultCommissionRateValue = 0.15m;

    public const int MaxPageSize = 200;

    public const int DefaultPageSize = 50;

    /// <summary>Test/API-only host'ları kapatır; kapatınca broker'a bağlanılmaz.</summary>
    public bool ConsumerEnabled { get; set; } = true;

    public string ExchangeName { get; set; } = "kirala.events";

    /// <summary>D-P26-7: tek kalıcı kuyruk; iki olay tipi aynı kuyruğa bağlanır.</summary>
    public string QueueName { get; set; } = "settlement.events";

    public string DeadLetterQueueName { get; set; } = "settlement.events.dlq";

    /// <summary>
    /// D-P26-7: kuyruğun bağlandığı routing anahtarları. Eski tek <c>RoutingKey</c> alanı paylaşılan
    /// tüketicide geriye uyumlu kalır; Settlement çoklu biçimi kullanır.
    /// </summary>
    public string[] RoutingKeys { get; set; } = ["booking.confirmed", "payment.refunded"];

    public ushort Prefetch { get; set; } = 10;

    /// <summary>D-P4-6: bu sayıya ulaşan mesaj DLQ'ya taşınır.</summary>
    public int MaxAttempts { get; set; } = 3;

    public int RetryDelayMilliseconds { get; set; } = 500;

    /// <summary>Pazarın oranı tanımlı değilse kullanılır (AC-2).</summary>
    public decimal DefaultCommissionRate { get; set; } = DefaultCommissionRateValue;

    /// <summary>
    /// Pazar bazlı komisyon oranları (<c>Settlement:CommissionRates:{US|DE|TR|RU}</c>).
    /// Sözlük karşılaştırması büyük/küçük harf duyarsızdır.
    /// </summary>
    public Dictionary<string, decimal> CommissionRates { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>AC-2: pazar oranı; pazar boş/bilinmiyorsa varsayılan oran.</summary>
    public decimal GetCommissionRate(string? marketId)
    {
        if (!string.IsNullOrWhiteSpace(marketId) && CommissionRates is not null)
        {
            foreach (var (market, rate) in CommissionRates)
            {
                if (string.Equals(market?.Trim(), marketId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return rate;
                }
            }
        }

        return DefaultCommissionRate;
    }

    /// <summary>
    /// AC-2: <c>0 ≤ oran &lt; 1</c>. Geçersiz değer startup'ta host'u durdurur (sessiz varsayılana
    /// düşülmez; yanlış komisyon muhasebe hatasıdır).
    /// </summary>
    public void Validate()
    {
        ValidateRate(nameof(DefaultCommissionRate), DefaultCommissionRate);

        if (CommissionRates is null)
        {
            return;
        }

        foreach (var (market, rate) in CommissionRates)
        {
            ValidateRate($"CommissionRates:{market}", rate);
        }
    }

    /// <summary>Yapılandırmayı bağlar ve doğrular; testler ve startup aynı yolu kullanır.</summary>
    public static SettlementOptions Read(IConfiguration configuration)
    {
        var options = configuration.GetSection(SectionName).Get<SettlementOptions>()
            ?? new SettlementOptions();

        options.Validate();
        return options;
    }

    private static void ValidateRate(string name, decimal rate)
    {
        if (rate < 0m || rate >= 1m)
        {
            throw new InvalidOperationException(
                $"{SectionName}:{name} geçersiz: {rate}. Komisyon oranı 0 ≤ oran < 1 olmalı.");
        }
    }
}
