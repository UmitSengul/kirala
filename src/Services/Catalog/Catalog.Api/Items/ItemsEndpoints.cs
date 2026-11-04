using System.Globalization;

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
        return app;
    }

    private static IResult GetItems(HttpRequest request)
    {
        var market = request.Headers.TryGetValue(MarketHeader, out var values)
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

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var page = ReadPaging(request, "page", DefaultPage, 1, int.MaxValue, errors);
        var pageSize = ReadPaging(request, "pageSize", DefaultPageSize, 1, MaxPageSize, errors);

        if (errors.Count > 0)
        {
            return Problem("request.invalid", errors);
        }

        var filtered = ItemsStore.ForMarket(market).ToList();
        var totalCount = filtered.Count;

        // long keeps page * pageSize from overflowing for page = int.MaxValue.
        var skip = ((long)page - 1) * pageSize;
        var items = skip >= totalCount
            ? new List<ItemDto>()
            : filtered.Skip((int)skip).Take(pageSize).ToList();

        return Results.Ok(new ItemsResponse(items, page, pageSize, totalCount));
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
}
