namespace Catalog.Api.Items;

public sealed record MoneyDto(decimal Amount, string Currency);

public sealed record ItemDto(Guid Id, string Title, MoneyDto Price);

public sealed record ItemsResponse(
    IReadOnlyList<ItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount);
