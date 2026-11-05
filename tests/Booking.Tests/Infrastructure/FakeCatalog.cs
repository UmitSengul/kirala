using System.Collections.Concurrent;
using Booking.Api.Booking.Ports;

namespace Booking.Tests.Infrastructure;

/// <summary>Test Catalog'u: pazar bazlı ürün + sayılan çağrı; vendorId fake olarak döner (C paketi).</summary>
public sealed class FakeCatalog : ICatalogClient
{
    private static readonly Guid DefaultVendorId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private readonly ConcurrentDictionary<Guid, (CatalogItem Item, string Market)> _items = new();
    private int _calls;

    public bool Unavailable { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>
    /// Testlerde eşzamanlılık penceresini büyütmek için: tüm istekler catalog çağrısına
    /// (idempotency lookup'ından sonra, tx1'den önce) geldiğinde birlikte devam eder.
    /// </summary>
    public Func<Task>? Gate { get; set; }

    public Guid DefaultVendorIdValue => DefaultVendorId;

    public Guid AddItem(
        string market = "DE",
        decimal amount = 45.00m,
        string currency = "EUR",
        string title = "Test item")
    {
        var id = Guid.NewGuid();
        _items[id] = (new CatalogItem(id, title, new Money(amount, currency), DefaultVendorId), market);
        return id;
    }

    public async Task<CatalogItem?> GetItemAsync(
        Guid itemId,
        string market,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _calls);

        if (Gate is { } gate)
        {
            await gate();
        }

        if (Unavailable)
        {
            throw new CatalogUnavailableException("catalog down");
        }

        var found = _items.TryGetValue(itemId, out var entry) && entry.Market == market;
        return found ? entry.Item : null;
    }
}
