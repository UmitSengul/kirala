namespace Search.Api.Backfill;

/// <summary>D-P4-7: backfill kaynağı Catalog REST'i. Testler sahte bir istemciyle değiştirir.</summary>
public interface ICatalogClient
{
    Task<CatalogItemsPage> GetItemsAsync(
        string market,
        int page,
        int pageSize,
        CancellationToken cancellationToken);
}

public sealed record CatalogItemsPage(
    IReadOnlyList<CatalogItem> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record CatalogItem(
    Guid Id,
    string Title,
    Guid VendorId,
    CatalogMoney Price,
    string? ImageUrl);

public sealed record CatalogMoney(decimal Amount, string Currency);
