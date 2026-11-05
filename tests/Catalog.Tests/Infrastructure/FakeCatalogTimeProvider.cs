namespace Catalog.Tests.Infrastructure;

/// <summary>Outbox testleri gerçek saati kullanmaz; published_at değeri sabit olmalı.</summary>
public sealed class FakeCatalogTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
