namespace Availability.Tests.Infrastructure;

/// <summary>Testlerde zamanı ileri almak için yerel <see cref="TimeProvider"/> (yeni paket yok).</summary>
public sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;

    public void Advance(TimeSpan delta) => _utcNow += delta;
}
