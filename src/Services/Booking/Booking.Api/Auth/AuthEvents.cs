using Booking.Api.Booking;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Booking.Api.Auth;

/// <summary>
/// D-P6-4: 401/403 gövdeleri mevcut <see cref="Problems"/> deseniyle aynı
/// (<c>application/problem+json</c> + <c>code</c> + <c>traceId</c>); <c>WWW-Authenticate: Bearer</c> korunur.
/// </summary>
internal static class AuthEvents
{
    public static Task ChallengeAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();
        context.Response.Headers.WWWAuthenticate = "Bearer";

        // Token hiç yoksa kimlik doğrulama denenmedi; token varsa imza/süre/issuer/audience hatası.
        var code = context.AuthenticateFailure is null
            ? AuthErrors.Unauthenticated
            : AuthErrors.InvalidToken;

        return Problems.FromCode(code, context.HttpContext).ExecuteAsync(context.HttpContext);
    }

    public static Task ForbiddenAsync(ForbiddenContext context)
        => Problems.FromCode(AuthErrors.Forbidden, context.HttpContext).ExecuteAsync(context.HttpContext);
}
