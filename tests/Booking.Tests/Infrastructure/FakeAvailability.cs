using Booking.Api.Booking.Ports;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// Gerçek <c>holds</c> semantiğini taklit eder: item+period → tek hold; Release aralığı yeniden açar;
/// Confirm sonrası aralık kapalıdır (AC-6/7/8). Testler durumu bu fake üzerinden doğrular.
/// </summary>
public sealed class FakeAvailability : IAvailabilityGateway
{
    private readonly object _gate = new();
    private readonly List<HoldRecord> _holds = [];

    private int _createCalls;
    private int _releaseCalls;
    private int _confirmCalls;
    private int _cancelReservationCalls;

    public bool FailCreate { get; set; }

    public bool FailRelease { get; set; }

    public bool FailConfirm { get; set; }

    public bool FailCancelReservation { get; set; }

    public int CreateHoldCalls => Volatile.Read(ref _createCalls);

    public int ReleaseHoldCalls => Volatile.Read(ref _releaseCalls);

    public int ConfirmHoldCalls => Volatile.Read(ref _confirmCalls);

    public int CancelReservationCalls => Volatile.Read(ref _cancelReservationCalls);

    public string? LastCancelReservationReason { get; private set; }

    public Guid? LastCancelReservationBookingId { get; private set; }

    /// <summary>
    /// Yarış testi kancası (AC-6): ilk <c>CancelReservation</c> çağrısından önce bir kez çalışır
    /// (müşteri iptali gibi başka bir yolun önce commit etmesini taklit eder).
    /// </summary>
    public Func<CancellationToken, Task>? BeforeCancelReservation { get; set; }

    public Task<HoldOutcome> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _createCalls);

        if (FailCreate)
        {
            return Task.FromResult<HoldOutcome>(new HoldOutcome.Unavailable());
        }

        if (end <= start)
        {
            return Task.FromResult<HoldOutcome>(new HoldOutcome.InvalidPeriod());
        }

        lock (_gate)
        {
            var byKey = _holds.FirstOrDefault(
                hold => hold.IdempotencyKey == idempotencyKey && hold.State != HoldState.Released);

            if (byKey is not null)
            {
                var sameRequest = byKey.ItemId == itemId && byKey.Start == start && byKey.End == end;
                return Task.FromResult<HoldOutcome>(sameRequest
                    ? new HoldOutcome.Created(byKey.Id, byKey.ExpiresAt)
                    : new HoldOutcome.AlreadyExists());
            }

            if (HasActiveOverlap(itemId, start, end))
            {
                return Task.FromResult<HoldOutcome>(new HoldOutcome.AlreadyExists());
            }

            var hold = new HoldRecord(
                Guid.NewGuid(), itemId, customerId, start, end, idempotencyKey, HoldState.Held);
            _holds.Add(hold);

            return Task.FromResult<HoldOutcome>(new HoldOutcome.Created(hold.Id, hold.ExpiresAt));
        }
    }

    public Task<ReleaseOutcome> ReleaseHoldAsync(Guid holdId, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _releaseCalls);

        if (FailRelease)
        {
            return Task.FromResult<ReleaseOutcome>(new ReleaseOutcome.Unavailable());
        }

        lock (_gate)
        {
            var hold = _holds.SingleOrDefault(candidate => candidate.Id == holdId);

            // Gerçek semantik: ReleaseHold yalnız held bırakır; confirmed terminaldir (D-P3-13).
            if (hold is null || hold.State != HoldState.Held)
            {
                return Task.FromResult<ReleaseOutcome>(new ReleaseOutcome.NotHeld());
            }

            hold.State = HoldState.Released;
            return Task.FromResult<ReleaseOutcome>(new ReleaseOutcome.Released());
        }
    }

    public Task<ConfirmOutcome> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _confirmCalls);

        if (FailConfirm)
        {
            return Task.FromResult<ConfirmOutcome>(new ConfirmOutcome.Unavailable());
        }

        lock (_gate)
        {
            var hold = _holds.SingleOrDefault(candidate => candidate.Id == holdId);

            if (hold is null || hold.State == HoldState.Released)
            {
                return Task.FromResult<ConfirmOutcome>(new ConfirmOutcome.HoldNotFound());
            }

            if (hold.State == HoldState.Confirmed)
            {
                hold.ReservationId ??= Guid.NewGuid();
                return Task.FromResult<ConfirmOutcome>(
                    new ConfirmOutcome.Confirmed(hold.ReservationId.Value));
            }

            hold.State = HoldState.Confirmed;
            hold.BookingId = bookingId;
            hold.ReservationId = Guid.NewGuid();

            return Task.FromResult<ConfirmOutcome>(
                new ConfirmOutcome.Confirmed(hold.ReservationId.Value));
        }
    }

    /// <summary>D-P3-13: onaylı rezervasyonu (veya held kaydı) iptal eder; booking_id uyuşmazsa NotFound.</summary>
    public async Task<CancelOutcome> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        // AC-6: yarış kancası yalnız bir kez; iç içe çağrı (müşteri iptali) kancayı yeniden tetiklemez.
        if (BeforeCancelReservation is { } hook)
        {
            BeforeCancelReservation = null;
            await hook(cancellationToken);
        }

        Interlocked.Increment(ref _cancelReservationCalls);

        lock (_gate)
        {
            LastCancelReservationReason = reason;
            LastCancelReservationBookingId = bookingId;
        }

        if (FailCancelReservation)
        {
            return new CancelOutcome.Unavailable();
        }

        lock (_gate)
        {
            var hold = _holds.SingleOrDefault(candidate => candidate.Id == holdId);

            if (hold is null || hold.State == HoldState.Released)
            {
                return new CancelOutcome.NotFound();
            }

            if (hold.State == HoldState.Confirmed
                && hold.BookingId is { } confirmedBooking
                && confirmedBooking != bookingId)
            {
                return new CancelOutcome.NotFound();
            }

            hold.State = HoldState.Released;
            return new CancelOutcome.Cancelled();
        }
    }

    /// <summary>Verilen aralık yeni hold alabilir mi? (Held/Confirmed hold'lar kapatır.)</summary>
    public bool IsAvailable(Guid itemId, DateTimeOffset start, DateTimeOffset end)
    {
        lock (_gate)
        {
            return !HasActiveOverlap(itemId, start, end);
        }
    }

    public int ActiveHoldCount(Guid itemId)
    {
        lock (_gate)
        {
            return _holds.Count(hold => hold.ItemId == itemId && IsActive(hold));
        }
    }

    public int TotalHoldCount
    {
        get
        {
            lock (_gate)
            {
                return _holds.Count;
            }
        }
    }

    public HoldRecord? FindHold(Guid holdId)
    {
        lock (_gate)
        {
            return _holds.SingleOrDefault(hold => hold.Id == holdId);
        }
    }

    private bool HasActiveOverlap(Guid itemId, DateTimeOffset start, DateTimeOffset end)
        => _holds.Any(hold => hold.ItemId == itemId
            && IsActive(hold)
            && hold.Start < end
            && hold.End > start);

    private static bool IsActive(HoldRecord hold)
        => hold.State is HoldState.Held or HoldState.Confirmed;
}

public enum HoldState
{
    Held,
    Confirmed,
    Released,
}

public sealed class HoldRecord(
    Guid id,
    Guid itemId,
    Guid customerId,
    DateTimeOffset start,
    DateTimeOffset end,
    string idempotencyKey,
    HoldState state)
{
    public Guid Id { get; } = id;

    public Guid ItemId { get; } = itemId;

    public Guid CustomerId { get; } = customerId;

    public DateTimeOffset Start { get; } = start;

    public DateTimeOffset End { get; } = end;

    public string IdempotencyKey { get; } = idempotencyKey;

    public DateTimeOffset ExpiresAt { get; } = DateTimeOffset.MaxValue;

    public HoldState State { get; set; } = state;

    public Guid? BookingId { get; set; }

    public Guid? ReservationId { get; set; }
}
