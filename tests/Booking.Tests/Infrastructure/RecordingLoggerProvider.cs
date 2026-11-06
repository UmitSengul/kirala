using Microsoft.Extensions.Logging;

namespace Booking.Tests.Infrastructure;

/// <summary>P18 AC-4: <c>refund.queue_exhausted</c> gibi log satırlarını doğrulamak için mesaj toplar.</summary>
public sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _messages = [];
    private readonly object _gate = new();

    public ILogger CreateLogger(string categoryName) => new RecordingLogger(this);

    public IReadOnlyList<string> Messages
    {
        get
        {
            lock (_gate)
            {
                return [.. _messages];
            }
        }
    }

    public string Join()
    {
        lock (_gate)
        {
            return string.Join(Environment.NewLine, _messages);
        }
    }

    public void Dispose()
    {
    }

    private void Add(string message)
    {
        lock (_gate)
        {
            _messages.Add(message);
        }
    }

    private sealed class RecordingLogger(RecordingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => owner.Add(formatter(state, exception));
    }
}
