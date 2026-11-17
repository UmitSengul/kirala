using Booking.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Booking.Api.Booking;

/// <summary>
/// Booking satırı/olay/outbox yazımları. Dış çağrılar burada yoktur; her metot tek transaction kullanır (D-P3-5).
/// </summary>
internal sealed class BookingSagaStore(BookingDbContext db, ILogger<BookingService> logger)
{
    public Task<Booking?> FindByIdAsync(Guid bookingId, Guid customerId, CancellationToken cancellationToken)
        => db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.Id == bookingId && candidate.CustomerId == customerId,
                cancellationToken);

    public Task<Booking?> FindExistingAsync(
        Guid customerId,
        Guid idempotencyKey,
        CancellationToken cancellationToken)
        => db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CustomerId == customerId
                    && candidate.IdempotencyKey == idempotencyKey,
                cancellationToken);

    public Result<BookingCreation> Replay(Booking existing, string requestHash)
        => existing.RequestHash == requestHash
            ? Result<BookingCreation>.Success(new BookingCreation(existing, Replayed: true))
            : Result<BookingCreation>.Failure(BookingErrors.IdempotencyConflict);

    /// <summary>tx1: booking + booking.created. Eşzamanlı aynı anahtarda 23505 → mevcut satırı oku (AC-4).</summary>
    public async Task<Result<BookingCreation>?> TryInsertAsync(
        Booking booking,
        string traceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var created = BookingEvents.Created(booking, traceId, now);
        db.Bookings.Add(booking);
        db.BookingEvents.Add(ToEntity(created, booking.Id));

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (HasSqlState(exception, "23505"))
        {
            db.ChangeTracker.Clear();

            var existing = await FindExistingAsync(booking.CustomerId, booking.IdempotencyKey, cancellationToken);
            if (existing is null)
            {
                logger.LogError(exception, "Idempotency unique ihlali ama kayıt yok: booking={BookingId}", booking.Id);
                return Result<BookingCreation>.Failure(BookingErrors.IdempotencyConflict);
            }

            return Replay(existing, booking.RequestHash);
        }
    }

    /// <summary>
    /// İptal tx2: guard'lı durum geçişi + <c>booking.cancelled</c> + outbox aynı transaction'da (AC-8/AC-11).
    /// <paramref name="reason"/> ve izinli kaynak durumları çağırana aittir: müşteri iptali
    /// (<c>customer_cancelled</c>; PendingPayment|Confirmed) veya reaper (<c>pending_timeout</c>; yalnız
    /// PendingPayment, D-P3b-4). Guard 0 satır derse yan etki yoktur.
    /// <para>
    /// P18 (D-P18-1): <paramref name="refundRequest"/> verilirse kalıcı iade niyeti de **aynı transaction'da**
    /// yazılır; commit düşerse booking durumu, olay/outbox ve iade satırı birlikte geri alınır (AC-1).
    /// </para>
    /// </summary>
    public async Task<bool> CommitCancellationAsync(
        Booking booking,
        string reason,
        BookingStatus[] allowedSourceStatuses,
        DateTimeOffset now,
        string traceId,
        CancellationToken cancellationToken,
        RefundRequest? refundRequest = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var affected = await db.Bookings
            .Where(candidate => candidate.Id == booking.Id
                && candidate.CustomerId == booking.CustomerId
                && allowedSourceStatuses.Contains(candidate.Status))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, BookingStatus.Cancelled)
                    .SetProperty(candidate => candidate.CancellationReason, reason)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

        if (affected == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var cancelled = BookingEvents.Cancelled(booking, reason, traceId, now);
        db.BookingEvents.Add(ToEntity(cancelled, booking.Id));
        db.OutboxMessages.Add(ToOutbox(cancelled));

        if (refundRequest is not null)
        {
            db.RefundRequests.Add(refundRequest);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        booking.Status = BookingStatus.Cancelled;
        booking.CancellationReason = reason;
        booking.UpdatedAt = now;
        return true;
    }

    /// <summary>
    /// P18: senkron iade 200 → kuyruk satırı <c>done</c> (D-P18-2). Koşul <c>status='pending'</c>'dir;
    /// eşzamanlı reaper bitirdiyse 0 satır döner ve yan etki olmaz.
    /// </summary>
    public Task<int> MarkRefundDoneAsync(
        Guid refundRequestId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
        => db.RefundRequests
            .Where(candidate => candidate.Id == refundRequestId
                && candidate.Status == RefundRequestStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, RefundRequestStatus.Done)
                    .SetProperty(candidate => candidate.LastError, (string?)null)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

    /// <summary>
    /// P18: senkron iade başarısız → satır <c>pending</c> kalır, <c>attempts=0</c>, <c>next_attempt_at=now</c>,
    /// kısa hata kodu (AC-1). Reaper aynı <c>idempotency_key</c> ile toplar.
    /// </summary>
    public Task<int> MarkRefundPendingAsync(
        Guid refundRequestId,
        string error,
        DateTimeOffset now,
        CancellationToken cancellationToken)
        => db.RefundRequests
            .Where(candidate => candidate.Id == refundRequestId
                && candidate.Status == RefundRequestStatus.Pending)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Attempts, 0)
                    .SetProperty(candidate => candidate.LastError, error)
                    .SetProperty(candidate => candidate.UpdatedAt, now)
                    .SetProperty(candidate => candidate.NextAttemptAt, now),
                cancellationToken);

    /// <summary>tx2 (saga): PendingPayment → Confirmed/Cancelled; event + outbox + telafi hataları birlikte.</summary>
    public async Task<bool> CommitTransitionAsync(
        Booking booking,
        BookingStatus target,
        string? cancellationReason,
        Guid? holdId,
        string? paymentReference,
        IReadOnlyList<CompensationFailure> compensationFailures,
        DateTimeOffset now,
        string traceId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var affected = await db.Bookings
            .Where(candidate => candidate.Id == booking.Id && candidate.Status == BookingStatus.PendingPayment)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, target)
                    .SetProperty(candidate => candidate.CancellationReason, cancellationReason)
                    .SetProperty(candidate => candidate.HoldId, holdId)
                    .SetProperty(candidate => candidate.PaymentReference, paymentReference)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

        if (affected == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var change = target == BookingStatus.Confirmed
            ? BookingEvents.Confirmed(booking, traceId, now)
            : BookingEvents.Cancelled(booking, cancellationReason!, traceId, now);

        db.BookingEvents.Add(ToEntity(change, booking.Id));

        if (target is BookingStatus.Confirmed or BookingStatus.Cancelled)
        {
            db.OutboxMessages.Add(ToOutbox(change));
        }

        foreach (var failure in compensationFailures)
        {
            var record = BookingEvents.CompensationFailed(booking, failure.Step, failure.Detail, traceId, now);
            db.BookingEvents.Add(ToEntity(record, booking.Id));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        booking.Status = target;
        booking.CancellationReason = cancellationReason;
        booking.HoldId = holdId;
        booking.PaymentReference = paymentReference;
        booking.UpdatedAt = now;
        db.Entry(booking).State = EntityState.Detached;
        return true;
    }

    /// <summary>
    /// D-P3-5 istisnası (AC-5): hold/period alınamadıysa tx1 satırı + event'leri tek transaction'da silinir.
    /// Satır artık <c>PendingPayment</c> değilse hiçbir şey silinmez (savunma).
    /// </summary>
    public async Task AbortPendingAsync(Booking booking, string reason, CancellationToken cancellationToken)
    {
        logger.LogInformation("booking.aborted bookingId={BookingId} reason={Reason}", booking.Id, reason);

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Önce event'ler; yalnız satır hâlâ PendingPayment ise (0 satırda temizlik yok).
            await db.BookingEvents
                .Where(entity => entity.BookingId == booking.Id
                    && db.Bookings.Any(candidate => candidate.Id == booking.Id
                        && candidate.Status == BookingStatus.PendingPayment))
                .ExecuteDeleteAsync(cancellationToken);

            var affected = await db.Bookings
                .Where(candidate => candidate.Id == booking.Id && candidate.Status == BookingStatus.PendingPayment)
                .ExecuteDeleteAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();

            if (affected == 0)
            {
                logger.LogError(
                    "booking.aborted atlandı: booking={BookingId} artık PendingPayment değil",
                    booking.Id);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "booking.aborted temizliği başarısız: booking={BookingId}", booking.Id);
        }
    }

    private static BookingEvent ToEntity(BookingEventRecord record, Guid bookingId) => new()
    {
        BookingId = bookingId,
        Type = record.Type,
        Payload = record.Json,
        OccurredAt = record.OccurredAt,
    };

    private static OutboxMessage ToOutbox(BookingEventRecord record) => new()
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
