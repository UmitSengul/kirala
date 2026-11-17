using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.Api.Outbox;

/// <summary>
/// D-P4-1: paylaşılan <see cref="Kirala.Messaging.Outbox.OutboxMetrics"/> uygulaması; Booking'e özgü
/// olan yalnız meter adıdır. P3b'deki <c>Kirala.Booking</c> adı korunur (AC-4).
/// </summary>
public sealed class OutboxMetrics : Kirala.Messaging.Outbox.OutboxMetrics
{
    public const string MeterName = "Kirala.Booking";

    public OutboxMetrics(
        IMeterFactory meterFactory,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        string? sourceKey = null)
        : base(meterFactory, scopeFactory, timeProvider, MeterName, sourceKey)
    {
    }
}
