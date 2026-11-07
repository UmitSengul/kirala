namespace Catalog.Tests.Infrastructure;

/// <summary>
/// P20-A: testlerin ilerletebildiği saat. Ürünün <c>updatedAt</c>'i (AC-6) ve
/// <c>deletedAt</c>'i (AC-7) sabit başlangıçtan hesaplanır; gerçek saat kullanılmaz.
/// </summary>
public sealed class ManualCatalogTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}
