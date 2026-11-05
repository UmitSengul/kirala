using System.Diagnostics.Metrics;

namespace Search.Tests.Infrastructure;

/// <summary>
/// <c>Kirala.Search</c> sayaçlarını MeterListener ile toplar. Metrik adları spec'tedir; testler
/// gerçek broker akışını bu sinyalle deterministik olarak bekler (Task.Delay ile yoklama yok).
/// </summary>
public sealed class MetricProbe : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly HashSet<string> _instrumentNames;
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _values = new(StringComparer.Ordinal);
    private readonly List<Waiter> _waiters = new();

    public MetricProbe(string meterName, params string[] instrumentNames)
    {
        _instrumentNames = new HashSet<string>(instrumentNames, StringComparer.Ordinal);

        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == meterName && _instrumentNames.Contains(instrument.Name))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };

        _listener.SetMeasurementEventCallback<long>(
            (instrument, measurement, tags, state) => Record(instrument.Name, measurement));

        _listener.Start();
    }

    public long Value(string name)
    {
        lock (_gate)
        {
            return _values.GetValueOrDefault(name);
        }
    }

    public Task WaitForAsync(string name, long minimum, TimeSpan timeout)
    {
        lock (_gate)
        {
            if (_values.GetValueOrDefault(name) >= minimum)
            {
                return Task.CompletedTask;
            }

            var waiter = new Waiter(name, minimum);
            _waiters.Add(waiter);
            return WaitWithTimeoutAsync(waiter, timeout);
        }
    }

    public void Dispose() => _listener.Dispose();

    private static async Task WaitWithTimeoutAsync(Waiter waiter, TimeSpan timeout)
    {
        try
        {
            await waiter.Completion.Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException(
                $"Metrik beklenen değere ulaşmadı: {waiter.Name} >= {waiter.Minimum} " +
                $"({timeout.TotalSeconds:0}s). Gerçek Mongo/Rabbit erişimi ve " +
                "KIRALA_TEST_MONGO/KIRALA_TEST_RABBIT ortamını kontrol edin.");
        }
    }

    private void Record(string name, long measurement)
    {
        List<Waiter>? completed = null;

        lock (_gate)
        {
            _values[name] = _values.GetValueOrDefault(name) + measurement;

            for (var index = _waiters.Count - 1; index >= 0; index--)
            {
                var waiter = _waiters[index];
                if (waiter.Name == name && _values[name] >= waiter.Minimum)
                {
                    completed ??= [];
                    completed.Add(waiter);
                    _waiters.RemoveAt(index);
                }
            }
        }

        if (completed is null)
        {
            return;
        }

        foreach (var waiter in completed)
        {
            waiter.Completion.TrySetResult();
        }
    }

    private sealed class Waiter(string name, long minimum)
    {
        public string Name { get; } = name;

        public long Minimum { get; } = minimum;

        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
