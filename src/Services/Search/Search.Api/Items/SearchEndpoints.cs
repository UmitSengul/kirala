using System.Globalization;
using Search.Api.Data;

namespace Search.Api.Items;

/// <summary>
/// D-P4-8: arama REST yüzeyi. Pazar <c>X-Market</c> başlığından çözülür (Catalog ile aynı
/// desen); pazar dışı ürün hiçbir sorguda dönmez, detayda 404 (varlık sızdırmaz).
/// </summary>
public static class SearchEndpoints
{
    public const string MarketInvalidCode = "market.invalid";
    public const string RequestInvalidCode = "request.invalid";
    public const string ItemNotFoundCode = "item.not_found";

    private const string MarketHeader = "X-Market";
    private const int DefaultPage = 1;
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 50;
    private const int MaxQueryLength = 100;

    private static readonly string[] SupportedMarkets = ["US", "DE", "TR", "RU"];

    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/search/items", SearchItems);
        app.MapGet("/api/search/items/{id}", GetItem);
        return app;
    }

    private static async Task<IResult> SearchItems(
        HttpRequest request,
        ItemSearchQueries queries,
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
        var query = ReadQuery(request, errors);

        if (errors.Count > 0)
        {
            return RequestProblem(errors);
        }

        var (items, totalCount) = await queries.SearchAsync(
            market,
            query,
            page,
            pageSize,
            cancellationToken);

        return Results.Ok(new SearchItemsResponse(
            items.Select(ToDto).ToArray(),
            page,
            pageSize,
            totalCount));
    }

    /// <summary>Detay yalnız kendi pazarında görünür; başka pazarda da 404 döner.</summary>
    private static async Task<IResult> GetItem(
        string id,
        HttpRequest request,
        ItemSearchQueries queries,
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

        var item = await queries.GetAsync(market, itemId, cancellationToken);
        return item is null ? ItemNotFound() : Results.Ok(ToDto(item));
    }

    private static SearchItemDto ToDto(SearchItemDocument item) => new(
        item.Id,
        item.MarketId,
        item.Title,
        item.VendorId,
        new SearchPriceDto((decimal)item.Price.Amount, item.Price.Currency),
        item.ImageUrl,
        item.UpdatedAt,
        item.IndexedAt);

    /// <summary>
    /// D-P4-8: <c>X-Market</c> zorunlu. Eksik/boş ve bilinmeyen pazar aynı kodla döner
    /// (<c>market.invalid</c>); ayrım <c>details</c> içinde taşınır. Değer büyük harfe çevrilir,
    /// böylece <c>us</c> geçerlidir.
    /// </summary>
    private static IResult? ValidateMarket(HttpRequest request, out string market)
    {
        market = request.Headers.TryGetValue(MarketHeader, out var values)
            ? values.ToString().Trim().ToUpperInvariant()
            : string.Empty;

        if (market.Length == 0)
        {
            return MarketProblem("required");
        }

        if (!SupportedMarkets.Contains(market, StringComparer.Ordinal))
        {
            return MarketProblem("unknown");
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

    /// <summary>
    /// <c>q</c> ≤ 100 karakter; boş/verilmezse pazarın tümü döner (D-P4-8). Sınır ham uzunluk
    /// üzerinden ölçülür (sözleşmedeki <c>maxLength</c>); kullanılan metin kırpılır.
    /// </summary>
    private static string? ReadQuery(HttpRequest request, IDictionary<string, string[]> errors)
    {
        var raw = request.Query["q"].ToString();

        if (raw.Length == 0)
        {
            return null;
        }

        if (raw.Length > MaxQueryLength)
        {
            errors["q"] = ["out_of_range"];
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static IResult MarketProblem(string reason) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: MarketInvalidCode,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = MarketInvalidCode,
                ["details"] = new Dictionary<string, string[]>
                {
                    ["market"] = [reason],
                },
            });

    private static IResult RequestProblem(IDictionary<string, string[]> errors) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: RequestInvalidCode,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = RequestInvalidCode,
                ["details"] = errors,
            });

    private static IResult ItemNotFound() =>
        Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: ItemNotFoundCode,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = ItemNotFoundCode,
            });
}
