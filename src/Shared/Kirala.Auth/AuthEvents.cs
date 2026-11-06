using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;

namespace Kirala.Auth;

/// <summary>
/// D-P6C-1: 401/403 gövdeleri Booking'in mevcut <c>Problems</c> deseniyle aynı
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

        return AuthProblem.WriteAsync(context.HttpContext, code);
    }

    public static Task ForbiddenAsync(ForbiddenContext context)
        => AuthProblem.WriteAsync(context.HttpContext, AuthErrors.Forbidden);
}
