using System.Globalization;

namespace Catalog.Api.Items;

/// <summary>
/// Public ve satıcı uçlarının ortak HTTP davranışı: <c>X-Market</c> doğrulaması, sayfalama ve
/// RFC 7807 problem üretimi. Public yanıt sözleşmesi değişmez (P3/P4 gerilemez).
/// </summary>
internal static class ItemsHttp
{
    public const string MarketHeader = "X-Market";
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    private static readonly string[] SupportedMarkets = ["US", "DE", "TR", "RU"];

    // D-P25-7: para birimi pazarınkidir; istemci doğrular, sunucu dayatır. Dönüşüm yok.
    private static readonly IReadOnlyDictionary<string, string> MarketCurrencies =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["US"] = "USD",
            ["DE"] = "EUR",
            ["TR"] = "TRY",
            ["RU"] = "RUB",
        };

    public static string CurrencyFor(string market) =>
        MarketCurrencies.TryGetValue(market, out var currency)
            ? currency
            : throw new ArgumentOutOfRangeException(nameof(market), market, "Bilinmeyen pazar.");

    /// <summary>Pazar başlığını doğrular; geçerliyse <c>null</c>, değilse 400 sonucu döner.</summary>
    public static IResult? ValidateMarket(HttpRequest request, out string market)
    {
        market = request.Headers.TryGetValue(MarketHeader, out var values)
            ? values.ToString().Trim().ToUpperInvariant()
            : string.Empty;

        if (market.Length == 0)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "market.required",
                new Dictionary<string, string[]> { ["market"] = ["required"] });
        }

        if (!SupportedMarkets.Contains(market, StringComparer.Ordinal))
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "market.unknown",
                new Dictionary<string, string[]> { ["market"] = ["unknown"] });
        }

        return null;
    }

    public static int ReadPaging(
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

    public static IResult Problem(
        int statusCode,
        string code,
        IDictionary<string, string[]>? errors = null)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
        };

        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        return Results.Problem(statusCode: statusCode, title: code, extensions: extensions);
    }

    public static IResult ItemNotFound() =>
        Problem(StatusCodes.Status404NotFound, "item.not_found");
}
