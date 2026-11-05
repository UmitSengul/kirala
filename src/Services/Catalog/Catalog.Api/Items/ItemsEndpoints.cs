using System.Globalization;
using Catalog.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Items;

public static class ItemsEndpoints
{
    private const string MarketHeader = "X-Market";
    private const int DefaultPage = 1;
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    private static readonly string[] SupportedMarkets = ["US", "DE", "TR", "RU"];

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
        var marketError = ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var page = ReadPaging(request, "page", DefaultPage, 1, int.MaxValue, errors);
        var pageSize = ReadPaging(request, "pageSize", DefaultPageSize, 1, MaxPageSize, errors);

        if (errors.Count > 0)
        {
            return Problem("request.invalid", errors);
        }

        var filtered = db.Items
            .AsNoTracking()
            .Where(item => item.Market == market);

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
        var marketError = ValidateMarket(request, out var market);
        if (marketError is not null)
        {
            return marketError;
        }

        if (!Guid.TryParse(id, out var itemId))
        {
            return ItemNotFound();
        }

        var item = await db.Items
            .AsNoTracking()
            .Where(candidate => candidate.Id == itemId && candidate.Market == market)
            .Select(candidate => new ItemDto(
                candidate.Id,
                candidate.Title,
                candidate.VendorId,
                new MoneyDto(candidate.Amount, candidate.Currency),
                candidate.ImageUrl))
            .SingleOrDefaultAsync(cancellationToken);

        return item is null ? ItemNotFound() : Results.Ok(item);
    }

    /// <summary>Pazar başlığını doğrular; geçerliyse <c>null</c>, değilse 400 sonucu döner.</summary>
    private static IResult? ValidateMarket(HttpRequest request, out string market)
    {
        market = request.Headers.TryGetValue(MarketHeader, out var values)
            ? values.ToString().Trim().ToUpperInvariant()
            : string.Empty;

        if (market.Length == 0)
        {
            return Problem("market.required", new Dictionary<string, string[]>
            {
                ["market"] = ["required"],
            });
        }

        if (!SupportedMarkets.Contains(market, StringComparer.Ordinal))
        {
            return Problem("market.unknown", new Dictionary<string, string[]>
            {
                ["market"] = ["unknown"],
            });
        }

        return null;
    }

    private static int ReadPaging(
        HttpRequest request,
        string name,
        int defaultValue,
        int min,
        int max,
        IDictionary<string, string[]> errors)
    {
        var raw = request.Query[name].ToString();

        if (string.IsNullOrWhiteSpace(raw))
        {
            return defaultValue;
        }

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            errors[name] = ["invalid"];
            return defaultValue;
        }

        if (value < min || value > max)
        {
            errors[name] = ["out_of_range"];
            return defaultValue;
        }

        return value;
    }

    private static IResult Problem(string code, IDictionary<string, string[]> errors) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: code,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["errors"] = errors,
            });

    private static IResult ItemNotFound() =>
        Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "item.not_found",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "item.not_found",
            });
}
