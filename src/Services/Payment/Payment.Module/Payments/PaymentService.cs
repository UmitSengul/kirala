using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Payment.Api.Data;
using Payment.Api.Providers;

namespace Payment.Api.Payments;

/// <summary>
/// Payment servis yüzeyi: authorize/capture/void/refund/get. Dış çağrı (sağlayıcı) ile
/// durum + outbox yazımı aynı transaction'da yürür; eşzamanlılık unique index ve
/// guard'lı durum güncellemeleriyle çözülür (D-P5-5).
/// </summary>
public sealed class PaymentService(
    PaymentDbContext db,
    IPaymentProvider provider,
    TimeProvider timeProvider,
    ILogger<PaymentService> logger)
{
    /// <summary>D-P17-4: yarışta koşullu güncelleme en fazla bu kadar taze denemeyle tekrarlanır.</summary>
    private const int RefundUpdateAttempts = 3;

    /// <summary>
    /// AC-1/AC-2/AC-3/AC-12: para doğrula, idempotency anahtarını sahiplen, sağlayıcıdan yetki al.
    /// Anahtar unique olduğu için eşzamanlı isteklerin yalnız biri sağlayıcıya gider; diğerleri
    /// 23505 sonrası mevcut kaydı okur (aynı gövde → 200, farklı gövde → 409).
    /// </summary>
    public async Task<Result<PaymentCreation>> AuthorizeAsync(
        AuthorizePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        var moneyResult = Money.Create(request.Amount, request.Currency);
        if (!moneyResult.IsSuccess)
        {
            return Result<PaymentCreation>.Failure(moneyResult.Error!);
        }

        var money = moneyResult.Value;
        var requestHash = RequestHash.Authorize(request.BookingId, request.CustomerId, money);

        var existing = await FindByIdempotencyKeyAsync(request.IdempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, requestHash);
        }

        var now = timeProvider.GetUtcNow();
        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            BookingId = request.BookingId,
            CustomerId = request.CustomerId,
            Amount = money.Amount,
            Currency = money.Currency,
            Status = PaymentStatus.Authorized,
            ProviderReference = null,
            IdempotencyKey = request.IdempotencyKey,
            RequestHash = requestHash,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Payments.Add(payment);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (HasSqlState(exception, "23505"))
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();

            var winner = await FindByIdempotencyKeyAsync(request.IdempotencyKey, cancellationToken);
            if (winner is null)
            {
                logger.LogError(
                    exception,
                    "idempotency unique ihlali ama kayıt yok: booking={BookingId}",
                    request.BookingId);
                return Result<PaymentCreation>.Failure(PaymentErrors.IdempotencyConflict);
            }

            return Replay(winner, requestHash);
        }

        ProviderOutcome outcome;
        try
        {
            outcome = await provider.AuthorizeAsync(money, request.Simulation, cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }

        switch (outcome)
        {
            case ProviderOutcome.Unavailable:
                // Sağlayıcıya ulaşılamadı: yetki kaydı da bırakılmaz (yeniden denenebilir).
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Result<PaymentCreation>.Failure(PaymentErrors.PaymentUnavailable);

            case ProviderOutcome.Declined:
                // AC-3: red kaydı silinmez; Declined terminal olarak kalır.
                payment.Status = PaymentStatus.Declined;
                payment.UpdatedAt = now;
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                db.Entry(payment).State = EntityState.Detached;
                return Result<PaymentCreation>.Failure(PaymentErrors.PaymentDeclined);

            case ProviderOutcome.Approved approved:
                payment.ProviderReference = approved.Reference;
                payment.UpdatedAt = now;
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                db.Entry(payment).State = EntityState.Detached;
                return Result<PaymentCreation>.Success(new PaymentCreation(payment, Replayed: false));

            default:
                throw new InvalidOperationException("Bilinmeyen sağlayıcı sonucu.");
        }
    }

    /// <summary>
    /// AC-4/AC-5: Authorized → Captured; <c>payment.captured</c> aynı transaction'da yazılır.
    /// Daha önce Captured ise yeni olay yazılmadan aynı kayıt döner (durumla idempotent).
    /// Sağlayıcı zaman aşımında guard geri alınır; ödeme Authorized kalır.
    /// </summary>
    public async Task<Result<Payment>> CaptureAsync(
        Guid paymentId,
        SimulationOutcome simulation,
        CancellationToken cancellationToken = default)
    {
        var payment = await db.Payments.SingleOrDefaultAsync(
            candidate => candidate.Id == paymentId,
            cancellationToken);

        if (payment is null)
        {
            return Result<Payment>.Failure(PaymentErrors.PaymentNotFound);
        }

        if (payment.Status == PaymentStatus.Captured)
        {
            return Result<Payment>.Success(payment);
        }

        if (payment.Status != PaymentStatus.Authorized || payment.ProviderReference is null)
        {
            return Result<Payment>.Failure(PaymentErrors.InvalidTransition);
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var affected = await db.Payments
            .Where(candidate => candidate.Id == paymentId && candidate.Status == PaymentStatus.Authorized)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, PaymentStatus.Captured)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

        if (affected == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return await ResolveCaptureRaceAsync(paymentId, cancellationToken);
        }

        var outcome = await provider.CaptureAsync(payment.ProviderReference, simulation, cancellationToken);

        if (outcome is ProviderOutcome.Unavailable)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Result<Payment>.Failure(PaymentErrors.PaymentUnavailable);
        }

        if (outcome is ProviderOutcome.Declined)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Result<Payment>.Failure(PaymentErrors.PaymentDeclined);
        }

        var captured = PaymentEvents.Captured(payment, TraceId.New(), now);
        db.OutboxMessages.Add(ToOutbox(captured));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        payment.Status = PaymentStatus.Captured;
        payment.UpdatedAt = now;
        db.Entry(payment).State = EntityState.Detached;
        return Result<Payment>.Success(payment);
    }

    /// <summary>AC-6: yalnız Authorized → Voided; Captured/Voided/Refunded/Declined → 409.</summary>
    public async Task<Result<Payment>> VoidAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var payment = await db.Payments.SingleOrDefaultAsync(
            candidate => candidate.Id == paymentId,
            cancellationToken);

        if (payment is null)
        {
            return Result<Payment>.Failure(PaymentErrors.PaymentNotFound);
        }

        if (payment.Status == PaymentStatus.Voided)
        {
            // D-P5-5 rev 2: void idempotent — sağlayıcı çağrısı ve olay yok.
            return Result<Payment>.Success(payment);
        }

        if (payment.Status != PaymentStatus.Authorized || payment.ProviderReference is null)
        {
            return Result<Payment>.Failure(PaymentErrors.InvalidTransition);
        }

        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var affected = await db.Payments
            .Where(candidate => candidate.Id == paymentId && candidate.Status == PaymentStatus.Authorized)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, PaymentStatus.Voided)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

        if (affected == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();

            var current = await db.Payments
                .AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);

            return current is null
                ? Result<Payment>.Failure(PaymentErrors.PaymentNotFound)
                : current.Status == PaymentStatus.Voided
                    ? Result<Payment>.Success(current)
                    : Result<Payment>.Failure(PaymentErrors.InvalidTransition);
        }

        var outcome = await provider.VoidAsync(payment.ProviderReference, cancellationToken);

        if (outcome is ProviderOutcome.Unavailable)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Result<Payment>.Failure(PaymentErrors.PaymentUnavailable);
        }

        if (outcome is ProviderOutcome.Declined)
        {
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return Result<Payment>.Failure(PaymentErrors.PaymentDeclined);
        }

        await transaction.CommitAsync(cancellationToken);

        payment.Status = PaymentStatus.Voided;
        payment.UpdatedAt = now;
        db.Entry(payment).State = EntityState.Detached;
        return Result<Payment>.Success(payment);
    }

    /// <summary>
    /// AC-1…AC-8: Captured/PartiallyRefunded → kısmi veya tam iade; <c>payment.refunded</c> aynı
    /// transaction'da yazılır. Tutar boşsa kalan bakiye iade edilir (D-P17-3). Koşullu güncelleme
    /// (<c>RefundedAmount = expected</c> + durum) kayıp güncellemeyi engeller (D-P17-4); yarışın
    /// kaybedeni taze bakiye ile yeniden dener, bakiye yetmiyorsa 409 <c>refund.exceeds_amount</c>.
    /// Sağlayıcı hatasında transaction geri alınır: iade satırı, olay ve bakiye değişmez (D-P17-5).
    /// Aynı anahtar + aynı istek → aynı <c>refundId</c> (tek satır); farklı gövde → 409.
    /// </summary>
    public async Task<Result<Refund>> RefundAsync(
        Guid paymentId,
        RefundRequest request,
        Guid idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var reason = NormalizeReason(request.Reason);
        if (reason is null)
        {
            return Result<Refund>.Failure(PaymentErrors.RequestInvalid);
        }

        // AC-4: aynı anahtar tekrarı sağlayıcıya gitmez ve ikinci kez düşmez.
        var existingRefund = await db.Refunds
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.IdempotencyKey == idempotencyKey,
                cancellationToken);

        if (existingRefund is not null)
        {
            return ReplayRefund(existingRefund, paymentId, request.Amount, reason);
        }

        for (var attempt = 1; attempt <= RefundUpdateAttempts; attempt++)
        {
            var payment = await db.Payments
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == paymentId,
                    cancellationToken);

            if (payment is null)
            {
                return Result<Refund>.Failure(PaymentErrors.PaymentNotFound);
            }

            var remaining = payment.Amount - payment.RefundedAmount;
            var requestedAmount = request.Amount ?? remaining;

            var moneyResult = Money.Create(requestedAmount, payment.Currency);
            if (!moneyResult.IsSuccess)
            {
                return Result<Refund>.Failure(moneyResult.Error!);
            }

            var money = moneyResult.Value;

            // AC-2/AC-6: tutar kalanı aşarsa 409; bu kontrol durum kontrolünden öncedir ki
            // tamamen iade edilmiş ödemede kalan (0) aşımı doğru kodu üretsin.
            if (money.Amount > remaining)
            {
                return Result<Refund>.Failure(PaymentErrors.RefundExceedsAmount);
            }

            if (payment.Status is not (PaymentStatus.Captured or PaymentStatus.PartiallyRefunded)
                || payment.ProviderReference is null)
            {
                return Result<Refund>.Failure(PaymentErrors.InvalidTransition);
            }

            var now = timeProvider.GetUtcNow();
            var expected = payment.RefundedAmount;
            var refundedAmount = expected + money.Amount;
            var status = refundedAmount == payment.Amount
                ? PaymentStatus.Refunded
                : PaymentStatus.PartiallyRefunded;

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // D-P17-4: kayıp güncelleme yok — beklenen bakiye + iade edilebilir durum koşulu.
            var affected = await db.Payments
                .Where(candidate => candidate.Id == paymentId
                    && candidate.RefundedAmount == expected
                    && (candidate.Status == PaymentStatus.Captured
                        || candidate.Status == PaymentStatus.PartiallyRefunded))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(candidate => candidate.RefundedAmount, refundedAmount)
                        .SetProperty(candidate => candidate.Status, status)
                        .SetProperty(candidate => candidate.UpdatedAt, now),
                    cancellationToken);

            if (affected == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();

                // Aynı anahtarı taşıyan eşzamanlı istek kazandıysa ona bağlan.
                var winner = await db.Refunds
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        candidate => candidate.IdempotencyKey == idempotencyKey,
                        cancellationToken);

                if (winner is not null)
                {
                    return ReplayRefund(winner, paymentId, request.Amount, reason);
                }

                // Farklı istek önce davrandı: taze bakiye/durum bir sonraki turda değerlendirilir.
                continue;
            }

            var outcome = await provider.RefundAsync(payment.ProviderReference, money, cancellationToken);

            if (outcome is ProviderOutcome.Unavailable)
            {
                // AC-7: bakiye/durum/iade/olay yazılmaz; aynı anahtarla yeniden denenebilir.
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Result<Refund>.Failure(PaymentErrors.PaymentUnavailable);
            }

            if (outcome is ProviderOutcome.Declined)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Result<Refund>.Failure(PaymentErrors.PaymentDeclined);
            }

            var refund = new Refund
            {
                Id = Guid.NewGuid(),
                PaymentId = paymentId,
                Amount = money.Amount,
                Currency = money.Currency,
                Status = RefundStatus.Refunded,
                Reason = reason,
                IdempotencyKey = idempotencyKey,
                CreatedAt = now,
            };

            db.Refunds.Add(refund);
            var refunded = PaymentEvents.Refunded(
                payment,
                refund,
                refundedAmount,
                payment.Amount - refundedAmount,
                TraceId.New(),
                now);
            db.OutboxMessages.Add(ToOutbox(refunded));

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (HasSqlState(exception, "23505"))
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();

                var winner = await db.Refunds
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        candidate => candidate.IdempotencyKey == idempotencyKey,
                        cancellationToken);

                return winner is null
                    ? Result<Refund>.Failure(PaymentErrors.IdempotencyConflict)
                    : ReplayRefund(winner, paymentId, request.Amount, reason);
            }

            await transaction.CommitAsync(cancellationToken);
            return Result<Refund>.Success(refund);
        }

        // Bounded deneme tükendi: taze bakiyeyle tek sonuç üret (D-P17-4).
        return await ResolveRefundRaceAsync(
            paymentId,
            idempotencyKey,
            request.Amount,
            reason,
            cancellationToken);
    }

    public async Task<Result<Payment>> GetAsync(
        Guid paymentId,
        CancellationToken cancellationToken = default)
    {
        var payment = await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);

        return payment is null
            ? Result<Payment>.Failure(PaymentErrors.PaymentNotFound)
            : Result<Payment>.Success(payment);
    }

    private Task<Payment?> FindByIdempotencyKeyAsync(Guid idempotencyKey, CancellationToken cancellationToken)
        => db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.IdempotencyKey == idempotencyKey,
                cancellationToken);

    private static Result<PaymentCreation> Replay(Payment existing, string requestHash)
        => existing.RequestHash == requestHash
            ? Result<PaymentCreation>.Success(new PaymentCreation(existing, Replayed: true))
            : Result<PaymentCreation>.Failure(PaymentErrors.IdempotencyConflict);

    private static Result<Refund> ReplayRefund(
        Refund existing,
        Guid paymentId,
        decimal? requestedAmount,
        string reason)
    {
        var sameRequest = existing.PaymentId == paymentId
            && (requestedAmount is null || requestedAmount == existing.Amount)
            && string.Equals(existing.Reason, reason, StringComparison.Ordinal);

        return sameRequest
            ? Result<Refund>.Success(existing)
            : Result<Refund>.Failure(PaymentErrors.IdempotencyConflict);
    }

    private async Task<Result<Payment>> ResolveCaptureRaceAsync(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();

        var current = await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);

        return current is null
            ? Result<Payment>.Failure(PaymentErrors.PaymentNotFound)
            : current.Status == PaymentStatus.Captured
                ? Result<Payment>.Success(current)
                : Result<Payment>.Failure(PaymentErrors.InvalidTransition);
    }

    private async Task<Result<Refund>> ResolveRefundRaceAsync(
        Guid paymentId,
        Guid idempotencyKey,
        decimal? requestedAmount,
        string reason,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();

        var winner = await db.Refunds
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.IdempotencyKey == idempotencyKey,
                cancellationToken);

        if (winner is not null)
        {
            return ReplayRefund(winner, paymentId, requestedAmount, reason);
        }

        var current = await db.Payments
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);

        if (current is null)
        {
            return Result<Refund>.Failure(PaymentErrors.PaymentNotFound);
        }

        var remaining = current.Amount - current.RefundedAmount;
        var effectiveAmount = requestedAmount ?? remaining;

        return effectiveAmount > remaining
            ? Result<Refund>.Failure(PaymentErrors.RefundExceedsAmount)
            : Result<Refund>.Failure(PaymentErrors.InvalidTransition);
    }

    private static string? NormalizeReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return RefundReasons.CustomerCancelled;
        }

        var normalized = reason.Trim().ToLowerInvariant();
        return RefundReasons.IsKnown(normalized) ? normalized : null;
    }

    private static OutboxMessage ToOutbox(PaymentEventRecord record) => new()
    {
        Id = record.EventId,
        Type = record.Type,
        Payload = record.Json,
        OccurredAt = record.OccurredAt,
        Attempts = 0,
    };

    private static bool HasSqlState(Exception exception, string sqlState)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: var state } && state == sqlState)
            {
                return true;
            }
        }

        return false;
    }
}
