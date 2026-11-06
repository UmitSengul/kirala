using Kirala.Auth;

namespace Payment.Api.Payments;

/// <summary>
/// HTTP hata eşlemesi: RFC 7807 <c>application/problem+json</c> + makine okunur <c>code</c> +
/// alan hataları; Türkçe/yerelleşmiş metin ve yığın izi yok.
/// </summary>
public static class Problems
{
    public static int StatusFor(string code) => code switch
    {
        PaymentErrors.RequestInvalid
            or PaymentErrors.AmountInvalid
            or PaymentErrors.CurrencyUnsupported
            or PaymentErrors.RefundPartialNotAllowed
            or PaymentErrors.SimulationNotAllowed => StatusCodes.Status400BadRequest,
        PaymentErrors.PaymentDeclined => StatusCodes.Status402PaymentRequired,
        PaymentErrors.PaymentNotFound => StatusCodes.Status404NotFound,
        // D-P17-4: kalan bakiyeyi aşan iade (ve yarışın kaybedeni) 409.
        PaymentErrors.RefundExceedsAmount
            or PaymentErrors.IdempotencyConflict
            or PaymentErrors.InvalidTransition => StatusCodes.Status409Conflict,
        PaymentErrors.PaymentUnavailable => StatusCodes.Status503ServiceUnavailable,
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

    public static IResult RequestInvalid(string field, string reason) => FromCode(
        PaymentErrors.RequestInvalid,
        errors: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [field] = [reason],
        });

    public static IResult RequestInvalid(IReadOnlyDictionary<string, string[]> errors)
        => FromCode(PaymentErrors.RequestInvalid, errors: errors);
}
