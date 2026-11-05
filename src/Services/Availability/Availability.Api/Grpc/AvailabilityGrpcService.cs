using Availability.Api.Availability;
using Grpc.Core;
using Kirala.Contracts.Availability.V1;
using DomainPeriod = Availability.Api.Availability.Period;
using ProtoPeriod = Kirala.Contracts.Availability.V1.Period;

namespace Availability.Api.Grpc;

/// <summary>
/// Sözleşme yüzeyi. İş kuralı içermez; doğrulama ve durum geçişleri <see cref="HoldService"/> içindedir.
/// <see cref="Result{T}.Error"/> kodları gRPC durum kodlarına burada çevrilir (AC-10).
/// </summary>
public sealed class AvailabilityGrpcService(HoldService holdService) : AvailabilityService.AvailabilityServiceBase
{
    public override async Task<CheckAvailabilityResponse> CheckAvailability(
        CheckAvailabilityRequest request,
        ServerCallContext context)
    {
        var result = await holdService.CheckAvailabilityAsync(
            request.ItemId,
            ToPeriod(request.Period),
            context.CancellationToken);

        ThrowIfFailed(result);

        return new CheckAvailabilityResponse
        {
            Available = result.Value!.Available,
            ConflictReason = result.Value.ConflictReason ?? string.Empty,
        };
    }

    public override async Task<CreateHoldResponse> CreateHold(
        CreateHoldRequest request,
        ServerCallContext context)
    {
        var result = await holdService.CreateHoldAsync(
            request.ItemId,
            ToPeriod(request.Period),
            request.CustomerId,
            request.TtlSeconds,
            request.IdempotencyKey,
            context.CancellationToken);

        ThrowIfFailed(result);

        return new CreateHoldResponse
        {
            HoldId = result.Value!.Id.ToString(),
            ExpiresAt = GrpcTime.ToTimestamp(result.Value.ExpiresAt),
        };
    }

    public override async Task<ReleaseHoldResponse> ReleaseHold(
        ReleaseHoldRequest request,
        ServerCallContext context)
    {
        var result = await holdService.ReleaseHoldAsync(request.HoldId, context.CancellationToken);

        ThrowIfFailed(result);

        return new ReleaseHoldResponse { Released = result.Value };
    }

    public override async Task<ConfirmHoldResponse> ConfirmHold(
        ConfirmHoldRequest request,
        ServerCallContext context)
    {
        var result = await holdService.ConfirmHoldAsync(
            request.HoldId,
            request.BookingId,
            context.CancellationToken);

        ThrowIfFailed(result);

        return new ConfirmHoldResponse { ReservationId = result.Value.ToString() };
    }

    public override async Task<CancelReservationResponse> CancelReservation(
        CancelReservationRequest request,
        ServerCallContext context)
    {
        var result = await holdService.CancelReservationAsync(
            request.HoldId,
            request.BookingId,
            request.Reason,
            context.CancellationToken);

        ThrowIfFailed(result);

        return new CancelReservationResponse { Cancelled = result.Value };
    }

    /// <summary>
    /// D-P2-3: ekipman saat diliminin kaynağı henüz açık (Catalog'da <c>time_zone</c> yok) ve
    /// <see cref="HoldService"/>'te takvim I/O metodu yok. Varsayımla UTC'ye düşmemek için yüzey
    /// <c>Unimplemented</c> döner; bağlama P2 sonrası açık konudur.
    /// </summary>
    public override Task<GetCalendarResponse> GetCalendar(GetCalendarRequest request, ServerCallContext context)
        => throw new RpcException(new Status(
            StatusCode.Unimplemented,
            "get_calendar: item time zone kaynağı yok (plan D-P2-3)"));

    private static DomainPeriod ToPeriod(ProtoPeriod? period)
    {
        if (period?.Start is null || period.End is null)
        {
            throw ToRpcException("invalid_period");
        }

        try
        {
            return new DomainPeriod(
                GrpcTime.ToDateTimeOffset(period.Start),
                GrpcTime.ToDateTimeOffset(period.End));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw ToRpcException("invalid_period");
        }
    }

    private static void ThrowIfFailed<T>(Result<T> result)
    {
        if (!result.IsSuccess)
        {
            throw ToRpcException(result.Error!);
        }
    }

    /// <summary>Paket §3 eşlemesi: already_exists → AlreadyExists; invalid_* → InvalidArgument; *_not_found → NotFound.</summary>
    private static RpcException ToRpcException(string error)
    {
        var statusCode = error switch
        {
            "already_exists" => StatusCode.AlreadyExists,
            "invalid_period" or "invalid_ttl" or "invalid_idempotency_key" => StatusCode.InvalidArgument,
            "item_not_found" or "hold_not_found" => StatusCode.NotFound,
            _ => StatusCode.Internal,
        };

        return new RpcException(new Status(statusCode, error));
    }
}
