using Booking.Api.Auth;

namespace Booking.Api.Booking;

/// <summary>
/// HTTP hata eşlemesi (paket P3-A2 §3). Gövde RFC 7807 <c>application/problem+json</c> +
/// makine okunur <c>code</c> + alan hataları; Türkçe/yerelleşmiş metin ve yığın izi yok.
/// </summary>
public static class Problems
{
    /// <summary>Servis kodunu HTTP durumuna çevirir; bilinmeyen kod savunma olarak 500 döner.</summary>
    public static int StatusFor(string code) => code switch
    {
        BookingErrors.MarketRequired
            or BookingErrors.MarketUnknown
            or BookingErrors.RequestInvalid
            or BookingErrors.PeriodInvalid
            or BookingErrors.PeriodInPast => StatusCodes.Status400BadRequest,
        BookingErrors.BookingNotFound
            or BookingErrors.ItemNotFound => StatusCodes.Status404NotFound,
        BookingErrors.AvailabilityConflict
            or BookingErrors.PaymentDeclined
            or BookingErrors.HoldExpired
            or BookingErrors.IdempotencyConflict
            or BookingErrors.InvalidTransition
            or BookingErrors.CancelWindowClosed => StatusCodes.Status409Conflict,
        BookingErrors.CatalogUnavailable
            or BookingErrors.AvailabilityUnavailable
            or BookingErrors.PaymentUnavailable => StatusCodes.Status503ServiceUnavailable,
        BookingErrors.PaymentRefundFailed => StatusCodes.Status502BadGateway,
        AuthErrors.Unauthenticated
            or AuthErrors.InvalidToken
            or AuthErrors.InvalidPrincipal => StatusCodes.Status401Unauthorized,
        AuthErrors.Forbidden => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status500InternalServerError,
    };

    public static IResult FromCode(
        string code,
        HttpContext? context = null,
        IReadOnlyDictionary<string, string[]>? errors = null)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
        };

        if (errors is { Count: > 0 })
        {
            extensions["errors"] = errors;
        }

        if (context is not null)
        {
            extensions["traceId"] = context.TraceIdentifier;
        }

        return Results.Problem(
            statusCode: StatusFor(code),
            title: code,
            extensions: extensions);
    }

    public static IResult MarketRequired() => FromCode(
        BookingErrors.MarketRequired,
        errors: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["market"] = ["required"],
        });

    public static IResult MarketUnknown() => FromCode(
        BookingErrors.MarketUnknown,
        errors: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["market"] = ["unknown"],
        });

    public static IResult RequestInvalid(string field, string reason) => FromCode(
        BookingErrors.RequestInvalid,
        errors: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [field] = [reason],
        });

    public static IResult RequestInvalid(IReadOnlyDictionary<string, string[]> errors)
        => FromCode(BookingErrors.RequestInvalid, errors: errors);
}
