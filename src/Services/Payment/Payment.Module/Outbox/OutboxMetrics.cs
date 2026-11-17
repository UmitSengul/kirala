using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace Payment.Api.Outbox;

/// <summary>
/// D-P4-1: paylaşılan <see cref="Kirala.Messaging.Outbox.OutboxMetrics"/> uygulaması; Payment'a özgü
/// olan yalnız meter adıdır. P5'teki <c>Kirala.Payment</c> adı korunur (AC-4).
/// </summary>
public sealed class OutboxMetrics : Kirala.Messaging.Outbox.OutboxMetrics
{
    public const string MeterName = "Kirala.Payment";

    public OutboxMetrics(
        IMeterFactory meterFactory,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        string? sourceKey = null)
        : base(meterFactory, scopeFactory, timeProvider, MeterName, sourceKey)
    {
    }
}
