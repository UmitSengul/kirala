using Microsoft.AspNetCore.Http;

namespace Kirala.Auth;

/// <summary>
/// D-P6C-1: 401/403 gövdeleri Booking'in mevcut <c>Problems</c> deseniyle birebir aynıdır
/// (<c>application/problem+json</c> + <c>code</c> + <c>traceId</c>; başlık = kod).
/// Paylaşılan kütüphane Booking'e bağımlı olamaz; bu yüzden problem üreteci buradadır.
/// </summary>
internal static class AuthProblem
{
    public static Task WriteAsync(HttpContext context, string code)
        => FromCode(code, context).ExecuteAsync(context);

    private static IResult FromCode(string code, HttpContext context)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier,
        };

        return Results.Problem(
            statusCode: StatusFor(code),
            title: code,
            extensions: extensions);
    }

    private static int StatusFor(string code) => code switch
    {
        AuthErrors.Unauthenticated
            or AuthErrors.InvalidToken
            or AuthErrors.InvalidPrincipal => StatusCodes.Status401Unauthorized,
        AuthErrors.Forbidden => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status500InternalServerError,
    };
}
