using Availability.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Data.Common;
using Npgsql;

namespace Availability.Api.Availability;

/// <summary>Müsaitlik sorgusu, hold yaşam döngüsü ve expire-on-read (D-P2-1…D-P2-8, D-P3-13).</summary>
public sealed class HoldService(
    AvailabilityDbContext db,
    TimeProvider timeProvider,
    ILogger<HoldService>? logger = null)
{
    // Opsiyonel logger testlerin 18 doğrudan örneklemesini kırmamak için; null ise sessiz değil, no-op logger.
    private readonly ILogger _logger = logger ?? NullLogger<HoldService>.Instance;

    public const int DefaultTtlSeconds = 480;
    public const int MinTtlSeconds = 60;
    public const int MaxTtlSeconds = 900;
    public const int MaxIdempotencyKeyLength = 128;

    /// <summary>K4: eşzamanlı hold yarışında deadlock/serialization için sınırlı deneme.</summary>
    private const int CreateHoldMaxAttempts = 5;

    /// <summary>Verilen aralık için tek cevap: müsait mi, değilse neden (AC-1, AC-2).</summary>
    public async Task<Result<AvailabilityCheck>> CheckAvailabilityAsync(
        string itemId,
        Period period,
        CancellationToken cancellationToken = default)
    {
        if (!period.TryValidate(out var periodError))
        {
            return Result<AvailabilityCheck>.Failure(periodError);
        }

        if (!Guid.TryParse(itemId, out var parsedItemId))
        {
            return Result<AvailabilityCheck>.Failure("item_not_found");
        }

        await ExpireOverdueAsync(cancellationToken);

        var statuses = await db.Holds
            .AsNoTracking()
            .Where(hold => hold.ItemId == parsedItemId
                && (hold.Status == HoldStatus.Held || hold.Status == HoldStatus.Confirmed)
                && hold.StartAt < period.End
                && hold.EndAt > period.Start)
            .Select(hold => hold.Status)
            .ToListAsync(cancellationToken);

        if (statuses.Count == 0)
        {
            return Result<AvailabilityCheck>.Success(new AvailabilityCheck(true, null));
        }

        var reason = statuses.Contains(HoldStatus.Confirmed) ? "booked" : "held";
        return Result<AvailabilityCheck>.Success(new AvailabilityCheck(false, reason));
    }

    /// <summary>
    /// Müsait aralıkta hold oluşturur; yarışta kaybeden <c>already_exists</c> alır (AC-3, AC-4).
    /// <para>
    /// K4 düzeltmesi: aynı item'a eşzamanlı create hold'lar Postgres EXCLUDE kısıtında deadlock
    /// fırtınası üretiyordu (50 paralel istekte binlerce <c>40P01</c>). İşlem item bazlı
    /// <c>pg_advisory_xact_lock</c> ile serileştirilir; ayrıca sınırlı (5) yeniden deneme vardır.
    /// Farklı item'lar paralel kalır; kalıcı çakışma yine <c>already_exists</c>'e döner.
    /// </para>
    /// </summary>
    public Task<Result<Hold>> CreateHoldAsync(
        string itemId,
        Period period,
        string customerId,
        int ttlSeconds,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
        => CreateHoldWithRetryAsync(itemId, period, customerId, ttlSeconds, idempotencyKey, cancellationToken);

    private async Task<Result<Hold>> CreateHoldWithRetryAsync(
        string itemId,
        Period period,
        string customerId,
        int ttlSeconds,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await CreateHoldCoreAsync(
                    itemId, period, customerId, ttlSeconds, idempotencyKey, cancellationToken);
            }
            catch (Exception exception) when (
                attempt < CreateHoldMaxAttempts
                && !cancellationToken.IsCancellationRequested
                && IsRetryableConcurrencyFailure(exception))
            {
                // Abort edilen transaction sonrası tracker temizlenir; bir sonraki deneme
                // idempotency/EXCLUDE kontrollerini yeniden yapar.
                db.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(10 * attempt), cancellationToken);
            }
        }
    }

    private async Task<Result<Hold>> CreateHoldCoreAsync(
        string itemId,
        Period period,
        string customerId,
        int ttlSeconds,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (!period.TryValidate(out var periodError))
        {
            return Result<Hold>.Failure(periodError);
        }

        // 0 = "gönderilmedi": gRPC int32 varsayılanı, TTL varsayılanına düşer (D-P2-4).
        var effectiveTtl = ttlSeconds == 0 ? DefaultTtlSeconds : ttlSeconds;
        if (effectiveTtl < MinTtlSeconds || effectiveTtl > MaxTtlSeconds)
        {
            return Result<Hold>.Failure("invalid_ttl");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            return Result<Hold>.Failure("invalid_idempotency_key");
        }

        // D-P2-5: varlık kontrolü yok; yalnızca biçimsel geçersizlik NOT_FOUND üretir.
        if (!Guid.TryParse(itemId, out var parsedItemId))
        {
            return Result<Hold>.Failure("item_not_found");
        }

        // K4: aynı item üzerinde eşzamanlı create hold'lar EXCLUDE kısıtında deadlock fırtınası
        // üretiyordu (ölçüm: 50 paralel istekte 5 binlerce 40P01). İşlem, item bazlı advisory
        // xact lock ile serileştirilir: farklı item'lar paralel kalır, aynı item zaten çakışır.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({itemId}))",
            cancellationToken);

        await ExpireOverdueAsync(cancellationToken);

        // D-P2-7: yalnız aktif (held/confirmed) hold replay edilir; terminal kayıt yeni hold üretir.
        var existing = await db.Holds
            .AsNoTracking()
            .SingleOrDefaultAsync(
                hold => hold.IdempotencyKey == idempotencyKey
                    && (hold.Status == HoldStatus.Held || hold.Status == HoldStatus.Confirmed),
                cancellationToken);

        if (existing is not null)
        {
            return ResolveActive(existing, parsedItemId, period);
        }

        var now = timeProvider.GetUtcNow();

        var hold = new Hold
        {
            Id = Guid.NewGuid(),
            ItemId = parsedItemId,
            CustomerId = customerId,
            StartAt = period.Start,
            EndAt = period.End,
            ExpiresAt = now.AddSeconds(effectiveTtl),
            Status = HoldStatus.Held,
            IdempotencyKey = idempotencyKey,
            BookingId = null,
            ReservationId = null,
            CreatedAt = now,
        };

        db.Holds.Add(hold);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result<Hold>.Success(hold);
        }
        catch (DbUpdateException exception) when (HasSqlState(exception, "23P01"))
        {
            // EXCLUDE kısıtı: aynı item + çakışan period. Yeniden deneme yok (D-P2-6).
            return Result<Hold>.Failure("already_exists");
        }
        catch (DbUpdateException exception) when (HasSqlState(exception, "23505"))
        {
            // Aynı idempotency_key eşzamanlı yazıldı; aktif kaydı oku ve döndür (D-P2-7).
            db.ChangeTracker.Clear();

            var concurrent = await db.Holds
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    hold => hold.IdempotencyKey == idempotencyKey
                        && (hold.Status == HoldStatus.Held || hold.Status == HoldStatus.Confirmed),
                    cancellationToken);

            return concurrent is null
                ? Result<Hold>.Failure("already_exists")
                : ResolveActive(concurrent, parsedItemId, period);
        }
    }

    /// <summary>Idempotent serbest bırakma: ikinci çağrı <c>released=false</c> döner (AC-6, D-P2-8).</summary>
    public async Task<Result<bool>> ReleaseHoldAsync(string holdId, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(holdId, out var parsedHoldId))
        {
            return Result<bool>.Failure("hold_not_found");
        }

        var now = timeProvider.GetUtcNow();

        var affected = await db.Holds
            .Where(hold => hold.Id == parsedHoldId
                && hold.Status == HoldStatus.Held
                && hold.ExpiresAt > now)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(hold => hold.Status, HoldStatus.Released),
                cancellationToken);

        if (affected > 0)
        {
            return Result<bool>.Success(true);
        }

        var exists = await db.Holds
            .AsNoTracking()
            .AnyAsync(hold => hold.Id == parsedHoldId, cancellationToken);

        return exists ? Result<bool>.Success(false) : Result<bool>.Failure("hold_not_found");
    }

    /// <summary>Hold'u rezervasyona çevirir; aynı booking_id tekrar gelirse aynı reservation_id döner (AC-7, D-P2-8).</summary>
    public async Task<Result<Guid>> ConfirmHoldAsync(
        string holdId,
        string bookingId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(holdId, out var parsedHoldId))
        {
            return Result<Guid>.Failure("hold_not_found");
        }

        var now = timeProvider.GetUtcNow();

        var hold = await db.Holds
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == parsedHoldId, cancellationToken);

        if (hold is null)
        {
            return Result<Guid>.Failure("hold_not_found");
        }

        if (hold.Status == HoldStatus.Confirmed)
        {
            return hold.BookingId == bookingId && hold.ReservationId is { } confirmedReservation
                ? Result<Guid>.Success(confirmedReservation)
                : Result<Guid>.Failure("already_exists");
        }

        if (hold.Status != HoldStatus.Held || hold.ExpiresAt <= now)
        {
            return Result<Guid>.Failure("hold_not_found");
        }

        var reservationId = Guid.NewGuid();

        var affected = await db.Holds
            .Where(candidate => candidate.Id == parsedHoldId
                && candidate.Status == HoldStatus.Held
                && candidate.ExpiresAt > now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, HoldStatus.Confirmed)
                    .SetProperty(candidate => candidate.BookingId, bookingId)
                    .SetProperty(candidate => candidate.ReservationId, reservationId),
                cancellationToken);

        if (affected == 1)
        {
            return Result<Guid>.Success(reservationId);
        }

        // Eşzamanlı confirm yarışını kaybettik: kazananın sonucunu oku.
        var current = await db.Holds
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == parsedHoldId, cancellationToken);

        if (current is null)
        {
            return Result<Guid>.Failure("hold_not_found");
        }

        if (current.Status == HoldStatus.Confirmed && current.BookingId == bookingId
            && current.ReservationId is { } currentReservation)
        {
            return Result<Guid>.Success(currentReservation);
        }

        return current.Status == HoldStatus.Confirmed
            ? Result<Guid>.Failure("already_exists")
            : Result<Guid>.Failure("hold_not_found");
    }

    /// <summary>
    /// Onaylı rezervasyonu (veya onaylanmamış canlı hold'u) iptal eder; aralık EXCLUDE kısıtından
    /// düşer (AC-11, D-P3-13). <c>released</c>/<c>expired</c> kayıtta yan etki yoktur; ikinci iptal
    /// idempotenttir. <c>reason</c> DB'de kolon olmadığı için yalnız loglanır.
    /// </summary>
    public async Task<Result<bool>> CancelReservationAsync(
        string holdId,
        string bookingId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(holdId, out var parsedHoldId))
        {
            return Result<bool>.Failure("hold_not_found");
        }

        // D-P2-1: TTL'i dolmuş held satırı okuma anında expired olur; artık aktif kilit değildir.
        await ExpireOverdueAsync(cancellationToken);

        var affected = await db.Holds
            .Where(hold => hold.Id == parsedHoldId
                && (hold.Status == HoldStatus.Held
                    || (hold.Status == HoldStatus.Confirmed && hold.BookingId == bookingId)))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(hold => hold.Status, HoldStatus.Cancelled),
                cancellationToken);

        if (affected > 0)
        {
            _logger.LogInformation(
                "CancelReservation: hold {HoldId} booking {BookingId} reason {Reason} -> cancelled",
                parsedHoldId,
                bookingId,
                reason);

            return Result<bool>.Success(true);
        }

        var current = await db.Holds
            .AsNoTracking()
            .Where(hold => hold.Id == parsedHoldId)
            .Select(hold => (HoldStatus?)hold.Status)
            .SingleOrDefaultAsync(cancellationToken);

        return current switch
        {
            null => Result<bool>.Failure("hold_not_found"),
            HoldStatus.Cancelled => Result<bool>.Success(true),
            // Başka rezervasyona ait onaylı kayıt: varlık sızdırma; aralık kapalı kalır.
            HoldStatus.Confirmed => Result<bool>.Failure("hold_not_found"),
            _ => Result<bool>.Success(false),
        };
    }

    /// <summary>Expire-on-read: süresi geçmiş <c>held</c> satırları tek UPDATE ile <c>expired</c> yapar (D-P2-1).</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();

        return await db.Holds
            .Where(hold => hold.Status == HoldStatus.Held && hold.ExpiresAt <= now)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(hold => hold.Status, HoldStatus.Expired),
                cancellationToken);
    }

    private static Result<Hold> ResolveActive(Hold existing, Guid itemId, Period period)
        => existing.ItemId == itemId
            && existing.StartAt == period.Start
            && existing.EndAt == period.End
            ? Result<Hold>.Success(existing)
            : Result<Hold>.Failure("already_exists");

    /// <summary>
    /// 40001 (serialization_failure) ve 40P01 (deadlock_detected) geçicidir. EF, retry stratejisi
    /// yokken bu hataları <see cref="InvalidOperationException"/> ("transient failure") içine sarar;
    /// bu yüzden iç zincirde <see cref="DbException.IsTransient"/> da kabul edilir.
    /// </summary>
    private static bool IsRetryableConcurrencyFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: "40001" or "40P01" })
            {
                return true;
            }

            if (current is DbException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSqlState(Exception exception, string sqlState)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: var state } && state == sqlState)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Müsaitlik cevabı: <c>ConflictReason</c> "held" | "booked" | null.</summary>
public readonly record struct AvailabilityCheck(bool Available, string? ConflictReason);
