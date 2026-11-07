using Settlement.Api.Domain;
using Settlement.Api.Ledger;

namespace Settlement.Api.Payouts;

/// <summary>AC-3: talep gövdesi. <c>Currency</c> null ise 400 <c>request.invalid</c>.</summary>
public sealed record PayoutRequestInput(decimal Amount, string? Currency);

/// <summary>AC-5: reddetme gövdesi; not isteğe bağlıdır.</summary>
public sealed record PayoutDecisionInput(string? Note);

public sealed record PayoutDto(
    Guid Id,
    Guid VendorId,
    decimal Amount,
    string Currency,
    string Status,
    string? Note,
    DateTimeOffset RequestedAt,
    DateTimeOffset? DecidedAt,
    Guid? DecidedBy);

/// <summary>AC-5: admin listesi; durum filtresi uygulanmış satırlar + toplam.</summary>
public sealed record PayoutListResponse(IReadOnlyList<PayoutDto> Items, int Total);

/// <summary>AC-7: satıcı özetinde açık talepler (rezerve tutar) ayrıca gösterilir.</summary>
public sealed record OpenPayoutDto(
    Guid Id,
    decimal Amount,
    string Currency,
    DateTimeOffset RequestedAt);

/// <summary>
/// AC-1/AC-2: satıcının kendi özeti. <c>currencies</c> şekli admin özetiyle aynıdır; D-P27-7
/// gereği açık talepler ayrı dizide döner (satıcı paneli "açık talep" gösterir).
/// </summary>
public sealed record VendorSelfSummaryResponse(
    Guid VendorId,
    IReadOnlyList<CurrencySummary> Currencies,
    IReadOnlyList<OpenPayoutDto> OpenPayouts);

/// <summary>AC-3/AC-4: talep oluşturma sonucu; endpoint HTTP durumuna eşler.</summary>
public enum PayoutCreateOutcome
{
    Created,
    Existing,
    Invalid,
    IdempotencyConflict,
    AlreadyRequested,
    InsufficientBalance,
}

public sealed record PayoutCreateResult(PayoutCreateOutcome Outcome, PayoutDto? Payout = null)
{
    public static PayoutCreateResult Invalid() => new(PayoutCreateOutcome.Invalid);
}

/// <summary>AC-5: karar sonucu. <c>NotFound</c> 404, <c>InvalidState</c> 409.</summary>
public enum PayoutDecisionOutcome
{
    Ok,
    NotFound,
    InvalidState,
}

public sealed record PayoutDecisionResult(PayoutDecisionOutcome Outcome, PayoutDto? Payout = null);

internal static class PayoutMapping
{
    public static PayoutDto ToDto(PayoutRequest payout)
        => new(
            payout.Id,
            payout.VendorId,
            payout.Amount,
            payout.Currency,
            payout.Status,
            payout.Note,
            payout.RequestedAt,
            payout.DecidedAt,
            payout.DecidedBy);

    public static OpenPayoutDto ToOpenDto(PayoutRequest payout)
        => new(payout.Id, payout.Amount, payout.Currency, payout.RequestedAt);
}
