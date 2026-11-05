namespace Kirala.Messaging.Tests;

/// <summary>Dispatcher testleri gerçek saati kullanmaz.</summary>
internal sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
