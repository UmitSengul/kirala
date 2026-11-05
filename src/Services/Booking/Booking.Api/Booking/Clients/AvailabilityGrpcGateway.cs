using Booking.Api.Booking.Ports;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Kirala.Contracts.Availability.V1;
using ProtoPeriod = Kirala.Contracts.Availability.V1.Period;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// Gerçek Availability gRPC istemcisi (P3-A2). D-P3-10: **her** çağrı 2 sn deadline taşır
/// (<see cref="TimeProvider"/> ile hesaplanır; <c>DateTime.UtcNow</c> yok).
/// <para>
/// Hata eşlemesi (paket §2): <c>ALREADY_EXISTS → AlreadyExists</c>, <c>NOT_FOUND → HoldNotFound</c>,
/// deadline/ağ/diğer <c>RpcException</c> → <c>Unavailable</c>. CancelReservation D-P3-13'ün tek iptal yoludur.
/// </para>
/// </summary>
public sealed class AvailabilityGrpcGateway : IAvailabilityGateway
{
    // INC-36: 2 sn, uzak Postgres'e yazan bir iç çağrı için dardı; AC-14 toplu koşuda
    // "availability.unavailable" ile nadiren düşüyordu (5 sn ve 30 sn ile 10/10 yeşil).
    // Payment iç çağrısının 5 sn bütçesiyle hizalı (D-P5-4).
    public const int DeadlineSeconds = 5;

    private readonly AvailabilityService.AvailabilityServiceClient _client;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AvailabilityGrpcGateway> _logger;

    public AvailabilityGrpcGateway(
        GrpcChannel channel,
        TimeProvider timeProvider,
        ILogger<AvailabilityGrpcGateway> logger)
    {
        ArgumentNullException.ThrowIfNull(channel);

        _client = new AvailabilityService.AvailabilityServiceClient(channel);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<HoldOutcome> CreateHoldAsync(
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end,
        Guid customerId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _client.CreateHoldAsync(
                new CreateHoldRequest
                {
                    ItemId = itemId.ToString(),
                    Period = NewPeriod(start, end),
                    // Availability tarafında müşteri kimliği opak string; UUID tel biçimi korunur.
                    CustomerId = customerId.ToString(),
                    // 0 = "gönderilmedi"; Availability varsayılan TTL'e düşer (D-P2-4).
                    TtlSeconds = 0,
                    IdempotencyKey = idempotencyKey,
                },
                Deadline(cancellationToken));

            if (Guid.TryParse(response.HoldId, out var holdId))
            {
                return new HoldOutcome.Created(holdId, response.ExpiresAt.ToDateTimeOffset());
            }

            // Sözleşme dışı yanıt: hold yok sayılmaz, 503'e düşer (sessiz veri kaybı olmasın).
            _logger.LogError("availability CreateHold geçersiz hold_id döndü: {HoldId}", response.HoldId);
            return new HoldOutcome.Unavailable();
        }
        catch (RpcException exception)
        {
            return exception.StatusCode switch
            {
                StatusCode.AlreadyExists => new HoldOutcome.AlreadyExists(),
                StatusCode.InvalidArgument => new HoldOutcome.InvalidPeriod(),
                // NOT_FOUND yalnız biçimsel item_id hatasında gelir; Booking her zaman UUID yollar.
                _ => CreateHoldUnavailable(exception),
            };
        }
    }

    public async Task<ReleaseOutcome> ReleaseHoldAsync(
        Guid holdId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _client.ReleaseHoldAsync(
                new ReleaseHoldRequest { HoldId = holdId.ToString() },
                Deadline(cancellationToken));

            // released=false: hold zaten terminal (idempotent; yan etki yok).
            return response.Released
                ? new ReleaseOutcome.Released()
                : new ReleaseOutcome.NotHeld();
        }
        catch (RpcException exception)
        {
            return exception.StatusCode switch
            {
                StatusCode.NotFound => new ReleaseOutcome.NotHeld(),
                _ => ReleaseHoldUnavailable(exception),
            };
        }
    }

    public async Task<ConfirmOutcome> ConfirmHoldAsync(
        Guid holdId,
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _client.ConfirmHoldAsync(
                new ConfirmHoldRequest
                {
                    HoldId = holdId.ToString(),
                    BookingId = bookingId.ToString(),
                },
                Deadline(cancellationToken));

            if (Guid.TryParse(response.ReservationId, out var reservationId))
            {
                return new ConfirmOutcome.Confirmed(reservationId);
            }

            _logger.LogError(
                "availability ConfirmHold geçersiz reservation_id döndü: {ReservationId}",
                response.ReservationId);
            return new ConfirmOutcome.Unavailable();
        }
        catch (RpcException exception)
        {
            return exception.StatusCode switch
            {
                StatusCode.NotFound => new ConfirmOutcome.HoldNotFound(),
                _ => ConfirmHoldUnavailable(exception),
            };
        }
    }

    public async Task<CancelOutcome> CancelReservationAsync(
        Guid holdId,
        Guid bookingId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _client.CancelReservationAsync(
                new CancelReservationRequest
                {
                    HoldId = holdId.ToString(),
                    BookingId = bookingId.ToString(),
                    Reason = reason,
                },
                Deadline(cancellationToken));

            // cancelled=false: kayıt başka terminal durumda (expired/released); yan etki yok.
            return response.Cancelled
                ? new CancelOutcome.Cancelled()
                : new CancelOutcome.NotFound();
        }
        catch (RpcException exception)
        {
            return exception.StatusCode switch
            {
                StatusCode.NotFound => new CancelOutcome.NotFound(),
                _ => CancelReservationUnavailable(exception),
            };
        }
    }

    /// <summary>D-P3-10: deadline her çağrıda taze hesaplanır (çağrı başına 2 sn).</summary>
    private CallOptions Deadline(CancellationToken cancellationToken) => new(
        deadline: _timeProvider.GetUtcNow().UtcDateTime.AddSeconds(DeadlineSeconds),
        cancellationToken: cancellationToken);

    private static ProtoPeriod NewPeriod(DateTimeOffset start, DateTimeOffset end) => new()
    {
        Start = Timestamp.FromDateTimeOffset(start),
        End = Timestamp.FromDateTimeOffset(end),
    };

    private HoldOutcome CreateHoldUnavailable(RpcException exception)
    {
        LogFailure("CreateHold", exception);
        return new HoldOutcome.Unavailable();
    }

    private ReleaseOutcome ReleaseHoldUnavailable(RpcException exception)
    {
        LogFailure("ReleaseHold", exception);
        return new ReleaseOutcome.Unavailable();
    }

    private ConfirmOutcome ConfirmHoldUnavailable(RpcException exception)
    {
        LogFailure("ConfirmHold", exception);
        return new ConfirmOutcome.Unavailable();
    }

    private CancelOutcome CancelReservationUnavailable(RpcException exception)
    {
        LogFailure("CancelReservation", exception);
        return new CancelOutcome.Unavailable();
    }

    private void LogFailure(string call, RpcException exception) => _logger.LogWarning(
        exception,
        "availability {Call} başarısız: {StatusCode} {Detail}",
        call,
        exception.StatusCode,
        exception.Status.Detail);
}
