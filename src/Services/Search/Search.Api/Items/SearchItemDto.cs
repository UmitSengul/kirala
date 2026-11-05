namespace Search.Api.Items;

/// <summary>
/// D-P4-8 / <c>contracts/openapi/search.yaml</c>: tek ürün. Para <see cref="decimal"/> olarak
/// döner (Mongo <c>Decimal128</c> → <c>decimal</c>, double yok); tarihler ISO-8601.
/// </summary>
public sealed record SearchItemDto(
    Guid Id,
    string MarketId,
    string Title,
    Guid VendorId,
    SearchPriceDto Price,
    string? ImageUrl,
    DateTimeOffset UpdatedAt,
    DateTimeOffset IndexedAt);

public sealed record SearchPriceDto(decimal Amount, string Currency);

/// <summary>D-P4-8: sayfalı arama yanıtı.</summary>
public sealed record SearchItemsResponse(
    IReadOnlyList<SearchItemDto> Items,
    int Page,
    int PageSize,
    long TotalCount);
