using Microsoft.EntityFrameworkCore;
using Settlement.Api.Data;
using Settlement.Api.Domain;

namespace Settlement.Api.Payouts;

/// <summary>
/// D-P27-1/2/4/5/6: payout simülasyonunun iş kuralları. Defter satırı yazılmaz; bakiye
/// <c>Σ vendor_amount − Σ payout(requested|paid)</c>. Talep oluşturma tek transaction'da
/// satıcı+para birimi advisory kilidiyle serileştirilir; kısmi unique indeks ikinci açık talebi,
/// idempotency anahtarı da çift tıklamayı DB katmanında kapatır.
/// </summary>
public sealed class PayoutService(SettlementDbContext db, TimeProvider timeProvider)
{
    public const int MaxIdempotencyKeyLength = 128;

    /// <summary><c>numeric(18,2)</c> üst sınırı; aşan tutar 500 yerine 400 üretir.</summary>
    public const decimal MaxAmount = 9999999999999999.99m;

    public async Task<PayoutCreateResult> CreateAsync(
        Guid vendorId,
        PayoutRequestInput input,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var currency = input.Currency?.Trim();

        if (currency is null || !SettlementValues.IsSupportedCurrency(currency))
        {
            return PayoutCreateResult.Invalid();
        }

        if (input.Amount <= 0m
            || decimal.Round(input.Amount, 2) != input.Amount
            || input.Amount > MaxAmount)
        {
            return PayoutCreateResult.Invalid();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // D-P27-5: aynı satıcı+para birimi için talep oluşturma sıraya girer; bakiye kontrolü ile
        // insert arasında başka bir talebin araya girmesi (ve negatif bakiye) engellenir.
        await db.Database.ExecuteSqlRawAsync(
            "SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))",
            [LockKey(vendorId, currency)],
            cancellationToken);

        var existing = await db.PayoutRequests
            .AsNoTracking()
            .SingleOrDefaultAsync(
                payout => payout.IdempotencyKey == idempotencyKey,
                cancellationToken);

        if (existing is not null)
        {
            await transaction.RollbackAsync(cancellationToken);

            // D-P27-4: aynı anahtar + aynı gövde → 200 aynı talep; farklı gövde → 409.
            return SameRequest(existing, vendorId, currency, input.Amount)
                ? new PayoutCreateResult(PayoutCreateOutcome.Existing, PayoutMapping.ToDto(existing))
                : new PayoutCreateResult(PayoutCreateOutcome.IdempotencyConflict);
        }

        var hasOpenRequest = await db.PayoutRequests
            .AsNoTracking()
            .AnyAsync(
                payout => payout.VendorId == vendorId
                    && payout.Currency == currency
                    && payout.Status == PayoutStatuses.Requested,
                cancellationToken);

        if (hasOpenRequest)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new PayoutCreateResult(PayoutCreateOutcome.AlreadyRequested);
        }

        var available = await GetAvailableAsync(vendorId, currency, cancellationToken);

        if (input.Amount > available)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new PayoutCreateResult(PayoutCreateOutcome.InsufficientBalance);
        }

        var now = timeProvider.GetUtcNow();
        var payout = new PayoutRequest
        {
            Id = Guid.NewGuid(),
            VendorId = vendorId,
            Currency = currency,
            Amount = input.Amount,
            Status = PayoutStatuses.Requested,
            IdempotencyKey = idempotencyKey,
            RequestedAt = now,
            CreatedAt = now,
        };

        db.PayoutRequests.Add(payout);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            // D-P27-4/5: yarış kaybı. Kısmi unique (açık talep) veya idempotency anahtarı çakışır;
            // transaction iptal edildiği için önce geri alınır, sonra kazanan satır okunur.
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();

            var winner = await db.PayoutRequests
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.IdempotencyKey == idempotencyKey,
                    cancellationToken);

            if (winner is not null)
            {
                return SameRequest(winner, vendorId, currency, input.Amount)
                    ? new PayoutCreateResult(PayoutCreateOutcome.Existing, PayoutMapping.ToDto(winner))
                    : new PayoutCreateResult(PayoutCreateOutcome.IdempotencyConflict);
            }

            return new PayoutCreateResult(PayoutCreateOutcome.AlreadyRequested);
        }

        return new PayoutCreateResult(PayoutCreateOutcome.Created, PayoutMapping.ToDto(payout));
    }

    /// <summary>AC-7: satıcının açık (<c>requested</c>) talepleri; en yeniden eskiye.</summary>
    public Task<List<OpenPayoutDto>> GetOpenPayoutsAsync(
        Guid vendorId,
        CancellationToken cancellationToken)
        => db.PayoutRequests
            .AsNoTracking()
            .Where(payout => payout.VendorId == vendorId && payout.Status == PayoutStatuses.Requested)
            .OrderByDescending(payout => payout.RequestedAt)
            .ThenByDescending(payout => payout.Id)
            .Select(payout => new OpenPayoutDto(
                payout.Id,
                payout.Amount,
                payout.Currency,
                payout.RequestedAt))
            .ToListAsync(cancellationToken);

    /// <summary>AC-5: admin listesi; durum filtresi zorunlu (varsayılan endpoint'te <c>requested</c>).</summary>
    public async Task<PayoutListResponse> GetPayoutsAsync(
        string status,
        CancellationToken cancellationToken)
    {
        var query = db.PayoutRequests
            .AsNoTracking()
            .Where(payout => payout.Status == status);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(payout => payout.RequestedAt)
            .ThenByDescending(payout => payout.Id)
            .Select(payout => new PayoutDto(
                payout.Id,
                payout.VendorId,
                payout.Amount,
                payout.Currency,
                payout.Status,
                payout.Note,
                payout.RequestedAt,
                payout.DecidedAt,
                payout.DecidedBy))
            .ToListAsync(cancellationToken);

        return new PayoutListResponse(items, total);
    }

    /// <summary>
    /// D-P27-6: koşullu geçiş (<c>WHERE status='requested'</c>). Etkilenen satır 0 ise mevcut
    /// duruma göre 404 (<c>payout.not_found</c>) veya 409 (<c>payout.invalid_state</c>) döner.
    /// </summary>
    public async Task<PayoutDecisionResult> DecideAsync(
        Guid id,
        string targetStatus,
        Guid adminId,
        string? note,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var query = db.PayoutRequests
            .Where(payout => payout.Id == id && payout.Status == PayoutStatuses.Requested);

        var affected = targetStatus == PayoutStatuses.Paid
            ? await query.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(payout => payout.Status, PayoutStatuses.Paid)
                    .SetProperty(payout => payout.DecidedAt, now)
                    .SetProperty(payout => payout.DecidedBy, adminId),
                cancellationToken)
            : await query.ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(payout => payout.Status, PayoutStatuses.Rejected)
                    .SetProperty(payout => payout.DecidedAt, now)
                    .SetProperty(payout => payout.DecidedBy, adminId)
                    .SetProperty(payout => payout.Note, note),
                cancellationToken);

        if (affected == 0)
        {
            var exists = await db.PayoutRequests
                .AsNoTracking()
                .AnyAsync(payout => payout.Id == id, cancellationToken);

            return new PayoutDecisionResult(
                exists ? PayoutDecisionOutcome.InvalidState : PayoutDecisionOutcome.NotFound);
        }

        var decided = await db.PayoutRequests
            .AsNoTracking()
            .SingleAsync(payout => payout.Id == id, cancellationToken);

        return new PayoutDecisionResult(PayoutDecisionOutcome.Ok, PayoutMapping.ToDto(decided));
    }

    /// <summary>D-P27-2: bakiye = defter − (requested+paid); rejected rezerv bırakmaz.</summary>
    public async Task<decimal> GetAvailableAsync(
        Guid vendorId,
        string currency,
        CancellationToken cancellationToken)
    {
        var earned = await db.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.VendorId == vendorId && entry.Currency == currency)
            .SumAsync(entry => (decimal?)entry.VendorAmount, cancellationToken) ?? 0m;

        var reserved = await db.PayoutRequests
            .AsNoTracking()
            .Where(payout => payout.VendorId == vendorId
                && payout.Currency == currency
                && (payout.Status == PayoutStatuses.Requested || payout.Status == PayoutStatuses.Paid))
            .SumAsync(payout => (decimal?)payout.Amount, cancellationToken) ?? 0m;

        return earned - reserved;
    }

    private static bool SameRequest(
        PayoutRequest existing,
        Guid vendorId,
        string currency,
        decimal amount)
        => existing.VendorId == vendorId
            && existing.Amount == amount
            && string.Equals(existing.Currency, currency, StringComparison.Ordinal);

    private static string LockKey(Guid vendorId, string currency)
        => $"{vendorId:N}:{currency}";
}
