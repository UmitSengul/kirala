using Kirala.Auth;
using Microsoft.AspNetCore.Http;
using Settlement.Api.Configuration;
using Settlement.Api.Ledger;

namespace Settlement.Api.Endpoints;

/// <summary>
/// AC-8: yalnız <c>admin</c> rolü. Tokensız 401, admin olmayan 403 paylaşılan
/// <see cref="AuthSetup"/> tarafından üretilir; iş hataları RFC 7807 + <c>code</c>'dur.
/// </summary>
public static class SettlementEndpoints
{
    public static IEndpointRouteBuilder MapSettlementEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/settlement")
            .RequireAuthorization(AuthPolicies.Admin);

        group.MapGet("/sellers/{vendorId:guid}/summary", GetSummaryAsync);
        group.MapGet("/sellers/{vendorId:guid}/ledger", GetLedgerAsync);
        group.MapGet("/bookings/{bookingId:guid}", GetBookingAsync);

        return app;
    }

    private static async Task<IResult> GetSummaryAsync(
        Guid vendorId,
        SettlementQueries queries,
        CancellationToken cancellationToken)
    {
        // Bilinmeyen satıcı hata değil: boş özet (AC-8).
        var summary = await queries.GetSummaryAsync(vendorId, cancellationToken);
        return Results.Ok(summary);
    }

    private static async Task<IResult> GetLedgerAsync(
        Guid vendorId,
        int? page,
        int? pageSize,
        string? currency,
        HttpContext http,
        SettlementQueries queries,
        CancellationToken cancellationToken)
    {
        var currentPage = page ?? 1;
        var currentPageSize = pageSize ?? SettlementOptions.DefaultPageSize;

        if (currentPage < 1)
        {
            return RequestInvalid(http, "page 1 veya daha büyük olmalı.");
        }

        if (currentPageSize < 1 || currentPageSize > SettlementOptions.MaxPageSize)
        {
            return RequestInvalid(
                http,
                $"pageSize 1 ile {SettlementOptions.MaxPageSize} arasında olmalı.");
        }

        var result = await queries.GetLedgerAsync(
            vendorId,
            currentPage,
            currentPageSize,
            currency,
            cancellationToken);

        return Results.Ok(result);
    }

    private static async Task<IResult> GetBookingAsync(
        Guid bookingId,
        HttpContext http,
        SettlementQueries queries,
        CancellationToken cancellationToken)
    {
        var result = await queries.GetBookingAsync(bookingId, cancellationToken);

        if (result is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "booking.not_found",
                extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["code"] = "booking.not_found",
                    ["traceId"] = http.TraceIdentifier,
                });
        }

        return Results.Ok(result);
    }

    private static IResult RequestInvalid(HttpContext http, string detail)
        => Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "request.invalid",
            detail: detail,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["code"] = "request.invalid",
                ["traceId"] = http.TraceIdentifier,
            });
}
