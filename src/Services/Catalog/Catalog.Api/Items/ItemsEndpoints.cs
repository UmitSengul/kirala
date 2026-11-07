using Catalog.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Items;

public static class ItemsEndpoints
{
    public static IEndpointRouteBuilder MapItemsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/items", GetItems);
        app.MapGet("/api/items/{id}", GetItem);
        return app;
    }

    private static async Task<IResult> GetItems(
        HttpRequest request,
        CatalogDbContext db,
        CancellationToken cancellationToken)
    {
        var marketError = ItemsHttp.ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var page = ItemsHttp.ReadPaging(request, "page", ItemsHttp.DefaultPage, 1, int.MaxValue, errors);
        var pageSize = ItemsHttp.ReadPaging(
            request,
            "pageSize",
            ItemsHttp.DefaultPageSize,
            1,
            ItemsHttp.MaxPageSize,
            errors);

        if (errors.Count > 0)
        {
            return ItemsHttp.Problem(StatusCodes.Status400BadRequest, "request.invalid", errors);
        }

        // P20-A (D-P25-3): yumuşak silinen ürün public listede görünmez.
        var filtered = db.Items
            .AsNoTracking()
            .Where(item => item.Market == market && item.DeletedAt == null);

        var totalCount = await filtered.CountAsync(cancellationToken);

        // long keeps page * pageSize from overflowing for page = int.MaxValue.
        var skip = ((long)page - 1) * pageSize;

        List<ItemDto> items = skip >= totalCount
            ? []
            : await filtered
                .OrderBy(item => item.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(item => new ItemDto(
                    item.Id,
                    item.Title,
                    item.VendorId,
                    new MoneyDto(item.Amount, item.Currency),
                    item.ImageUrl))
                .ToListAsync(cancellationToken);

        return Results.Ok(new ItemsResponse(items, page, pageSize, totalCount));
    }

    /// <summary>Detay yalnızca ürünün kendi pazarında görünür; başka pazarda 404 (varlık sızdırılmaz).</summary>
    private static async Task<IResult> GetItem(
        string id,
        HttpRequest request,
        CatalogDbContext db,
        CancellationToken cancellationToken)
    {
        var marketError = ItemsHttp.ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        if (!Guid.TryParse(id, out var itemId))
        {
            return ItemsHttp.ItemNotFound();
        }

        var item = await db.Items
            .AsNoTracking()
            .Where(candidate => candidate.Id == itemId
                && candidate.Market == market
                && candidate.DeletedAt == null)
            .Select(candidate => new ItemDto(
                candidate.Id,
                candidate.Title,
                candidate.VendorId,
                new MoneyDto(candidate.Amount, candidate.Currency),
                candidate.ImageUrl))
            .SingleOrDefaultAsync(cancellationToken);

        return item is null ? ItemsHttp.ItemNotFound() : Results.Ok(item);
    }
}
