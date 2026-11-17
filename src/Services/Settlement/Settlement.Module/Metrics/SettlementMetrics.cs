using System.Diagnostics.Metrics;
using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Logging;

namespace Settlement.Api.Metrics;

/// <summary>
/// AC-9: Settlement sayaçları + DLQ gözlemcisi. Paylaşılan tüketici DLQ kararını bildirir;
/// <c>settlement.event_rejected</c> log'u burada düşer (sır yok; yalnız kuyruk/neden).
/// </summary>
public sealed class SettlementMetrics : IConsumerObserver
{
    public const string MeterName = "Kirala.Settlement";
    public const string SaleRecordedTotalName = "settlement.sale_recorded_total";
    public const string RefundRecordedTotalName = "settlement.refund_recorded_total";
    public const string DuplicateTotalName = "settlement.event_duplicate_total";
    public const string RejectedTotalName = "settlement.event_rejected_total";

    private readonly Counter<long> _saleRecorded;
    private readonly Counter<long> _refundRecorded;
    private readonly Counter<long> _duplicate;
    private readonly Counter<long> _rejected;
    private readonly ILogger<SettlementMetrics> _logger;

    public SettlementMetrics(IMeterFactory meterFactory, ILogger<SettlementMetrics> logger)
    {
        _logger = logger;

        var meter = meterFactory.Create(MeterName);

        _saleRecorded = meter.CreateCounter<long>(
            SaleRecordedTotalName,
            unit: "{entry}",
            description: "Deftere yazılan satış satırı sayısı.");
        _refundRecorded = meter.CreateCounter<long>(
            RefundRecordedTotalName,
            unit: "{entry}",
            description: "Deftere yazılan iade (ters kayıt) satırı sayısı.");
        _duplicate = meter.CreateCounter<long>(
            DuplicateTotalName,
            unit: "{message}",
            description: "Inbox'ta görülen (duplicate) olay sayısı.");
        _rejected = meter.CreateCounter<long>(
            RejectedTotalName,
            unit: "{message}",
            description: "MaxAttempts sonunda DLQ'ya düşen olay sayısı.");
    }

    public void RecordSale() => _saleRecorded.Add(1);

    public void RecordRefund() => _refundRecorded.Add(1);

    public void RecordDuplicate() => _duplicate.Add(1);

    public void OnDeadLettered(string queueName, string reason)
    {
        _rejected.Add(1);
        _logger.LogWarning(
            "settlement.event_rejected queue={Queue} reason={Reason}",
            queueName,
            reason);
    }
}
