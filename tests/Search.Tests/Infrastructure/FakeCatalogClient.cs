using Search.Api.Backfill;

namespace Search.Tests.Infrastructure;

/// <summary>
/// D-P4-7: Catalog REST'i taklit eder. İstenen pazar/sayfa/ boyutunu kaydeder; testler hem
/// sayfalamayı hem de açılışta hiç istek atılmadığını doğrular.
/// </summary>
public sealed class FakeCatalogClient(
    IReadOnlyDictionary<string, IReadOnlyList<CatalogItem>> itemsByMarket) : ICatalogClient
{
    private readonly object _gate = new();

    public List<CatalogRequest> Requests { get; } = [];

    public Exception? Failure { get; init; }

    /// <summary>Bu istek numarasından itibaren Catalog erişilemez (kısmi backfill testi).</summary>
    public int? FailOnRequestNumber { get; init; }

    public TaskCompletionSource FirstRequest { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<CatalogItemsPage> GetItemsAsync(
        string market,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        int requestNumber;

        lock (_gate)
        {
            Requests.Add(new CatalogRequest(market, page, pageSize));
            requestNumber = Requests.Count;
        }

        FirstRequest.TrySetResult();

        if (Failure is not null)
        {
            throw Failure;
        }

        if (FailOnRequestNumber is { } failAt && requestNumber >= failAt)
        {
            throw new HttpRequestException($"catalog down on request {requestNumber} (test)");
        }

        var items = itemsByMarket.TryGetValue(market, out var marketItems)
            ? marketItems
            : [];

        var pageItems = items
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArray();

        return Task.FromResult(new CatalogItemsPage(pageItems, page, pageSize, items.Count));
    }

    public static CatalogItem Item(
        Guid id,
        string title,
        decimal amount,
        string currency,
        Guid? vendorId = null,
        string? imageUrl = null) =>
        new(id, title, vendorId ?? Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"),
            new CatalogMoney(amount, currency), imageUrl);
}

public sealed record CatalogRequest(string Market, int Page, int PageSize);
