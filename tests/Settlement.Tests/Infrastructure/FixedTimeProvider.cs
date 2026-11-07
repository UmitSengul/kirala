namespace Settlement.Tests.Infrastructure;

/// <summary>Testlerde deterministik zaman; üretimde <see cref="TimeProvider.System"/> kullanılır.</summary>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
