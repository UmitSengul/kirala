using Availability.Tests.Infrastructure;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Kirala.Contracts.Availability.V1;

namespace Availability.Tests;

/// <summary>
/// AC-10: deadline zorunluluğu ve iş hatası kodlarının gRPC durum kodlarına eşlenmesi.
/// Çağrılar gerçek bir <see cref="GrpcChannel"/> üzerinden, TestServer handler'ı ile yapılır.
/// </summary>
[Collection("availability-db")]
public sealed class GrpcSurfaceTests(AvailabilityFixture fixture) : IAsyncLifetime
{
    private AvailabilityApiFactory _factory = null!;
    private GrpcChannel _channel = null!;
    private AvailabilityService.AvailabilityServiceClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new AvailabilityApiFactory(fixture.Database.ConnectionString);
        // P6-C2: gRPC yüzeyi servis kimliği ister; test gövdeleri değişmez, yalnız kanal token taşır.
        _channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.Create("booking-availability"));
        _client = new AvailabilityService.AvailabilityServiceClient(_channel);

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _channel.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task AC_10_deadline_olmadan_cagri_invalid_argument_doner()
    {
        var start = Now();

        var call = _client.CheckAvailabilityAsync(new CheckAvailabilityRequest
        {
            ItemId = Guid.NewGuid().ToString(),
            Period = NewPeriod(start, start.AddHours(1)),
        });

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.InvalidArgument, exception.StatusCode);
        Assert.Equal("deadline required", exception.Status.Detail);
    }

    [Fact]
    public async Task AC_10_gecersiz_period_invalid_argument_koduyla_doner()
    {
        var start = Now();

        var call = _client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = Guid.NewGuid().ToString(),
                // Bitiş başlangıca eşit: period geçersiz (D-P2-4).
                Period = NewPeriod(start, start),
                CustomerId = "customer-1",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.InvalidArgument, exception.StatusCode);
        Assert.Equal("invalid_period", exception.Status.Detail);
    }

    [Fact]
    public async Task AC_10_gecersiz_item_id_not_found_koduyla_doner()
    {
        var start = Now();

        var call = _client.CheckAvailabilityAsync(
            new CheckAvailabilityRequest
            {
                ItemId = "abc",
                Period = NewPeriod(start, start.AddHours(1)),
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.NotFound, exception.StatusCode);
        Assert.Equal("item_not_found", exception.Status.Detail);
    }

    [Fact]
    public async Task AC_10_ayni_anahtar_farkli_period_already_exists_koduyla_doner()
    {
        var itemId = Guid.NewGuid().ToString();
        var idempotencyKey = NewKey();
        var before = Now();
        var firstStart = before.AddHours(1);

        var created = await _client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId,
                Period = NewPeriod(firstStart, firstStart.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = idempotencyKey,
            },
            Deadline());

        Assert.NotEmpty(created.HoldId);

        // AC-3: expires_at = oluşturma anı + varsayılan TTL (480 sn), period başlangıcı değil.
        var after = Now();
        Assert.InRange(
            created.ExpiresAt.ToDateTimeOffset(),
            before.AddSeconds(480),
            after.AddSeconds(480));

        var conflictingStart = firstStart.AddHours(2);
        var call = _client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId,
                Period = NewPeriod(conflictingStart, conflictingStart.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = idempotencyKey,
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.AlreadyExists, exception.StatusCode);
        Assert.Equal("already_exists", exception.Status.Detail);
    }

    [Fact]
    public async Task AC_10_deadline_ile_cagri_basarili_yanit_doner()
    {
        var itemId = Guid.NewGuid().ToString();
        var start = Now().AddHours(1);

        var created = await _client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId,
                Period = NewPeriod(start, start.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        Assert.NotEmpty(created.HoldId);

        var check = await _client.CheckAvailabilityAsync(
            new CheckAvailabilityRequest
            {
                ItemId = itemId,
                Period = NewPeriod(start, start.AddHours(1)),
            },
            Deadline());

        Assert.False(check.Available);
        Assert.Equal("held", check.ConflictReason);

        var released = await _client.ReleaseHoldAsync(
            new ReleaseHoldRequest { HoldId = created.HoldId },
            Deadline());

        Assert.True(released.Released);
    }

    [Fact]
    public async Task AC_11_grpc_cancel_reservation_ve_baska_booking_id_not_found()
    {
        var itemId = Guid.NewGuid().ToString();
        var start = Now().AddHours(1);

        var created = await _client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId,
                Period = NewPeriod(start, start.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        await _client.ConfirmHoldAsync(
            new ConfirmHoldRequest { HoldId = created.HoldId, BookingId = "booking-1" },
            Deadline());

        var cancelled = await _client.CancelReservationAsync(
            new CancelReservationRequest
            {
                HoldId = created.HoldId,
                BookingId = "booking-1",
                Reason = "customer_cancelled",
            },
            Deadline());

        Assert.True(cancelled.Cancelled);

        var freed = await _client.CheckAvailabilityAsync(
            new CheckAvailabilityRequest
            {
                ItemId = itemId,
                Period = NewPeriod(start, start.AddHours(1)),
            },
            Deadline());

        Assert.True(freed.Available);

        // booking_id uyuşmazlığı: varlık sızdırılmaz, NOT_FOUND döner ve aralık kapalı kalır.
        var second = await _client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId,
                Period = NewPeriod(start, start.AddHours(1)),
                CustomerId = "customer-2",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        await _client.ConfirmHoldAsync(
            new ConfirmHoldRequest { HoldId = second.HoldId, BookingId = "booking-2" },
            Deadline());

        var rejected = _client.CancelReservationAsync(
            new CancelReservationRequest
            {
                HoldId = second.HoldId,
                BookingId = "booking-1",
                Reason = "customer_cancelled",
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => rejected.ResponseAsync);

        Assert.Equal(StatusCode.NotFound, exception.StatusCode);
        Assert.Equal("hold_not_found", exception.Status.Detail);

        var blocked = await _client.CheckAvailabilityAsync(
            new CheckAvailabilityRequest
            {
                ItemId = itemId,
                Period = NewPeriod(start, start.AddHours(1)),
            },
            Deadline());

        Assert.False(blocked.Available);
        Assert.Equal("booked", blocked.ConflictReason);
    }

    [Fact]
    public async Task AC_10_get_calendar_unimplemented_doner()
    {
        var start = Now();

        var call = _client.GetCalendarAsync(
            new GetCalendarRequest
            {
                ItemId = Guid.NewGuid().ToString(),
                From = Timestamp.FromDateTimeOffset(start),
                To = Timestamp.FromDateTimeOffset(start.AddDays(1)),
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.Unimplemented, exception.StatusCode);
        Assert.Contains("D-P2-3", exception.Status.Detail);
    }

    private static DateTimeOffset Now() => TimeProvider.System.GetUtcNow();

    /// <summary>Test çağrıları deadline taşımak zorunda (AC-10).</summary>
    private static CallOptions Deadline() => new(
        deadline: TimeProvider.System.GetUtcNow().UtcDateTime.AddSeconds(30));

    private static Period NewPeriod(DateTimeOffset start, DateTimeOffset end) => new()
    {
        Start = Timestamp.FromDateTimeOffset(start),
        End = Timestamp.FromDateTimeOffset(end),
    };

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
