namespace Catalog.Api.Items;

public sealed record MoneyDto(decimal Amount, string Currency);

public sealed record ItemDto(Guid Id, string Title, Guid VendorId, MoneyDto Price, string? ImageUrl);

public sealed record ItemsResponse(
    IReadOnlyList<ItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount);

/// <summary>
/// P20-A: satıcı uçlarının yanıtı. Public <see cref="ItemDto"/> sözleşmesi değişmez; satıcı
/// panelinin gösterdiği ek alanlar (<c>market</c>, <c>updatedAt</c>) burada taşınır.
/// </summary>
public sealed record VendorItemDto(
    Guid Id,
    string Market,
    string Title,
    Guid VendorId,
    MoneyDto Price,
    string? ImageUrl,
    DateTimeOffset UpdatedAt)
{
    public static VendorItemDto From(Item item) =>
        new(
            item.Id,
            item.Market,
            item.Title,
            item.VendorId,
            new MoneyDto(item.Amount, item.Currency),
            item.ImageUrl,
            item.UpdatedAt);
}

public sealed record VendorItemsResponse(
    IReadOnlyList<VendorItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount);
