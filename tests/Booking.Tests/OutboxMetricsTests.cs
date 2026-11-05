using System.Diagnostics.Metrics;
using Booking.Api.Booking;
using Booking.Api.Outbox;
using Booking.Tests.Infrastructure;
using Kirala.Messaging.Outbox;
using OutboxMetrics = Booking.Api.Outbox.OutboxMetrics;
using OutboxMessage = Booking.Api.Booking.OutboxMessage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Booking.Tests;

/// <summary>AC-8: <c>outbox.published_total</c> ve <c>outbox.pending_age_seconds</c> MeterListener ile.</summary>
[Collection("booking-db")]
public class OutboxMetricsTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_8_metrikler_yayini_ve_bekleyeni_gosterir()
    {
        await using (var seedDb = fixture.CreateDbContext())
        {
            await seedDb.OutboxMessages.ExecuteDeleteAsync();
            seedDb.OutboxMessages.Add(NewOutbox(BookingFixture.Now.AddSeconds(-30)));
            await seedDb.SaveChangesAsync();
        }

        var measuredPublished = new List<(long Value, string? Type)>();
        var measuredAge = new List<double>();

        using var listener = new MeterListener();

        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter.Name == OutboxMetrics.MeterName
                && (instrument.Name == OutboxMetrics.PublishedTotalName
                    || instrument.Name == OutboxMetrics.PendingAgeSecondsName))
            {
                current.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (instrument.Name != OutboxMetrics.PublishedTotalName)
            {
                return;
            }

            string? type = null;
            foreach (var tag in tags)
            {
                if (tag.Key == OutboxMetrics.TypeTag)
                {
                    type = tag.Value as string;
                }
            }

            measuredPublished.Add((measurement, type));
        });

        listener.SetMeasurementEventCallback<double>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == OutboxMetrics.PendingAgeSecondsName)
            {
                measuredAge.Add(measurement);
            }
        });

        listener.Start();

        var clock = fixture.CreateClock();
        await using var provider = fixture.BuildOutboxServiceProvider(clock);
        var metrics = provider.GetRequiredService<OutboxMetrics>();

        // Bekleyen satır varken yaş > 0 (occurred_at 30 sn önce).
        listener.RecordObservableInstruments();
        var pendingAge = Assert.Single(measuredAge);
        Assert.True(pendingAge > 0, $"bekleyen yaş pozitif olmalı, gelen: {pendingAge}");
        Assert.Equal(30, pendingAge, 3);

        var transport = new FakeOutboxTransport();
        var dispatcher = new OutboxDispatcher(
            provider.GetRequiredService<IServiceScopeFactory>(),
            transport,
            Options.Create(new OutboxOptions { BatchSize = 20 }),
            metrics,
            clock,
            NullLogger<OutboxDispatcher>.Instance);

        Assert.Equal(1, await dispatcher.RunOnceAsync(CancellationToken.None));

        // Yayın başına bir sayaç artışı ve type etiketi.
        var published = Assert.Single(measuredPublished);
        Assert.Equal(1, published.Value);
        Assert.Equal("booking.confirmed", published.Type);

        // Bekleyen kalmadığında gauge 0 (sınır değeri).
        measuredAge.Clear();
        listener.RecordObservableInstruments();
        Assert.Equal(0, Assert.Single(measuredAge));
    }

    private static OutboxMessage NewOutbox(DateTimeOffset occurredAt)
    {
        var eventId = Guid.NewGuid();
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            eventId,
            type = "booking.confirmed",
            schemaVersion = 1,
            occurredAt,
            producer = "booking",
            traceId = "trace-metrics",
            payload = new { bookingId = Guid.NewGuid() },
        });

        return new OutboxMessage
        {
            Id = eventId,
            Type = "booking.confirmed",
            Payload = payload,
            OccurredAt = occurredAt,
            Attempts = 0,
        };
    }
}
