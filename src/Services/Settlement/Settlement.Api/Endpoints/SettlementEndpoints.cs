using Kirala.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Settlement.Api.Configuration;
using Settlement.Api.Domain;
using Settlement.Api.Ledger;
using Settlement.Api.Payouts;

namespace Settlement.Api.Endpoints;

/// <summary>
/// P20-B admin uçları + P20-C satıcı uçları. Roller kesişmez (D-P27-3): <c>/api/settlement/*</c>
/// yalnız <c>admin</c>, <c>/api/settlement/me/*</c> yalnız <c>vendor</c>. Satıcı kimliği parametre
/// değil, yalnız token <c>sub</c>'ıdır. İş hataları RFC 7807 + <c>code</c>'dur.
/// </summary>
public static class SettlementEndpoints
{
    private const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapSettlementEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/settlement")
            .RequireAuthorization(AuthPolicies.Admin);

        admin.MapGet("/sellers/{vendorId:guid}/summary", GetSummaryAsync);
        admin.MapGet("/sellers/{vendorId:guid}/ledger", GetLedgerAsync);
        admin.MapGet("/bookings/{bookingId:guid}", GetBookingAsync);
        admin.MapGet("/payouts", GetPayoutsAsync);
        admin.MapPost("/payouts/{id:guid}/paid", MarkPaidAsync);
        admin.MapPost("/payouts/{id:guid}/rejected", MarkRejectedAsync);

        // D-P27-3: parametresiz satıcı yolu; IDOR yüzeyi yok.
        var me = app.MapGroup("/api/settlement/me")
            .RequireAuthorization(AuthPolicies.Vendor);

        me.MapGet("/summary", GetMySummaryAsync);
        me.MapGet("/ledger", GetMyLedgerAsync);
        me.MapPost("/payouts", CreatePayoutAsync);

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

    private static Task<IResult> GetLedgerAsync(
        Guid vendorId,
        int? page,
        int? pageSize,
        string? currency,
        HttpContext http,
        SettlementQueries queries,
        CancellationToken cancellationToken)
        => GetLedgerPageAsync(
            vendorId,
            page,
            pageSize,
            currency,
            http,
            queries,
            cancellationToken);

    private static async Task<IResult> GetBookingAsync(
        Guid bookingId,
        HttpContext http,
        SettlementQueries queries,
        CancellationToken cancellationToken)
    {
        var result = await queries.GetBookingAsync(bookingId, cancellationToken);

        if (result is null)
        {
            return Problem(http, StatusCodes.Status404NotFound, "booking.not_found");
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> GetMySummaryAsync(
        HttpContext http,
        SettlementQueries queries,
        PayoutService payouts,
        CancellationToken cancellationToken)
    {
        if (ReadSubject(http) is not { } vendorId)
        {
            return InvalidPrincipal(http);
        }

        var summary = await queries.GetSummaryAsync(vendorId, cancellationToken);
        var openPayouts = await payouts.GetOpenPayoutsAsync(vendorId, cancellationToken);

        return Results.Ok(new VendorSelfSummaryResponse(
            summary.VendorId,
            summary.Currencies,
            openPayouts));
    }

    private static async Task<IResult> GetMyLedgerAsync(
        int? page,
        int? pageSize,
        string? currency,
        HttpContext http,
        SettlementQueries queries,
        CancellationToken cancellationToken)
    {
        if (ReadSubject(http) is not { } vendorId)
        {
            return InvalidPrincipal(http);
        }

        return await GetLedgerPageAsync(
            vendorId,
            page,
            pageSize,
            currency,
            http,
            queries,
            cancellationToken);
    }

    /// <summary>
    /// D-P27-4/5: <c>Idempotency-Key</c> zorunlu. 201 yeni talep, 200 aynı anahtar+gövde,
    /// 409 <c>idempotency.conflict</c> / <c>payout.already_requested</c> /
    /// <c>payout.insufficient_balance</c>, 400 <c>request.invalid</c>.
    /// </summary>
    private static async Task<IResult> CreatePayoutAsync(
        PayoutRequestInput input,
        HttpContext http,
        PayoutService payouts,
        CancellationToken cancellationToken)
    {
        if (ReadSubject(http) is not { } vendorId)
        {
            return InvalidPrincipal(http);
        }

        var idempotencyKey = http.Request.Headers[IdempotencyHeader].ToString().Trim();

        if (idempotencyKey.Length == 0
            || idempotencyKey.Length > PayoutService.MaxIdempotencyKeyLength)
        {
            return RequestInvalid(http, "Idempotency-Key zorunlu (en fazla 128 karakter).");
        }

        var result = await payouts.CreateAsync(vendorId, input, idempotencyKey, cancellationToken);

        return result.Outcome switch
        {
            PayoutCreateOutcome.Created => Results.Created(
                $"/api/settlement/payouts/{result.Payout!.Id}",
                result.Payout),
            PayoutCreateOutcome.Existing => Results.Ok(result.Payout),
            PayoutCreateOutcome.Invalid => RequestInvalid(http, "amount ve currency geçersiz."),
            PayoutCreateOutcome.IdempotencyConflict => Problem(
                http,
                StatusCodes.Status409Conflict,
                "idempotency.conflict"),
            PayoutCreateOutcome.AlreadyRequested => Problem(
                http,
                StatusCodes.Status409Conflict,
                "payout.already_requested"),
            PayoutCreateOutcome.InsufficientBalance => Problem(
                http,
                StatusCodes.Status409Conflict,
                "payout.insufficient_balance"),
            _ => throw new InvalidOperationException($"Bilinmeyen payout sonucu: {result.Outcome}"),
        };
    }

    private static async Task<IResult> GetPayoutsAsync(
        string? status,
        HttpContext http,
        PayoutService payouts,
        CancellationToken cancellationToken)
    {
        var filter = string.IsNullOrWhiteSpace(status) ? PayoutStatuses.Requested : status.Trim();

        if (!PayoutStatuses.IsValid(filter))
        {
            return RequestInvalid(http, "status requested|paid|rejected olmalı.");
        }

        var result = await payouts.GetPayoutsAsync(filter, cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> MarkPaidAsync(
        Guid id,
        HttpContext http,
        PayoutService payouts,
        CancellationToken cancellationToken)
    {
        if (ReadSubject(http) is not { } adminId)
        {
            return InvalidPrincipal(http);
        }

        var result = await payouts.DecideAsync(
            id,
            PayoutStatuses.Paid,
            adminId,
            note: null,
            cancellationToken);

        return DecisionResult(http, result);
    }

    private static async Task<IResult> MarkRejectedAsync(
        Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] PayoutDecisionInput? input,
        HttpContext http,
        PayoutService payouts,
        CancellationToken cancellationToken)
    {
        if (ReadSubject(http) is not { } adminId)
        {
            return InvalidPrincipal(http);
        }

        var result = await payouts.DecideAsync(
            id,
            PayoutStatuses.Rejected,
            adminId,
            input?.Note,
            cancellationToken);

        return DecisionResult(http, result);
    }

    private static async Task<IResult> GetLedgerPageAsync(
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

    private static IResult DecisionResult(HttpContext http, PayoutDecisionResult result)
        => result.Outcome switch
        {
            PayoutDecisionOutcome.Ok => Results.Ok(result.Payout),
            PayoutDecisionOutcome.NotFound => Problem(
                http,
                StatusCodes.Status404NotFound,
                "payout.not_found"),
            PayoutDecisionOutcome.InvalidState => Problem(
                http,
                StatusCodes.Status409Conflict,
                "payout.invalid_state"),
            _ => throw new InvalidOperationException($"Bilinmeyen karar sonucu: {result.Outcome}"),
        };

    private static Guid? ReadSubject(HttpContext http)
        => Guid.TryParse(http.User.FindFirst(AuthClaims.Subject)?.Value, out var subject)
            && subject != Guid.Empty
                ? subject
                : null;

    private static IResult InvalidPrincipal(HttpContext http)
        => Problem(http, StatusCodes.Status403Forbidden, AuthErrors.InvalidPrincipal);

    private static IResult RequestInvalid(HttpContext http, string detail)
        => Problem(http, StatusCodes.Status400BadRequest, "request.invalid", detail);

    private static IResult Problem(
        HttpContext http,
        int statusCode,
        string code,
        string? detail = null)
        => Results.Problem(
            statusCode: statusCode,
            title: code,
            detail: detail,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["code"] = code,
                ["traceId"] = http.TraceIdentifier,
            });
}
