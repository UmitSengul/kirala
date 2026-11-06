using System.Net;
using System.Net.Http.Headers;
using Availability.Api.Availability;
using Availability.Tests.Infrastructure;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Kirala.Contracts.Availability.V1;
using Microsoft.EntityFrameworkCore;
using ProtoPeriod = Kirala.Contracts.Availability.V1.Period;

namespace Availability.Tests;

/// <summary>
/// P6-C2 §C: Availability gRPC kimliği. Gerçek RS256 test anahtarı ve gerçek JwtBearer yolu koşar;
/// token'lar <see cref="TestServiceTokens"/> ile üretilir. AC-29 health anonim + tokensız gRPC
/// <c>Unauthenticated</c>; AC-30 servis token'ı mutlu yol; AC-31 kullanıcı token'ı
/// <c>PermissionDenied</c>; AC-32 süresi geçmiş/yanlış imza <c>Unauthenticated</c>.
/// </summary>
[Collection("availability-db")]
public sealed class AvailabilityAuthTests(AvailabilityFixture fixture) : IAsyncLifetime
{
    private AvailabilityApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new AvailabilityApiFactory(fixture.Database.ConnectionString);

        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>AC-29: probe/healthcheck kırılmaz; /health tokensız 200.</summary>
    [Fact]
    public async Task AC_29_Health_anonim_200()
    {
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>AC-29: tokensız gRPC <c>Unauthenticated</c>; HTTP/2 yanıtı <c>www-authenticate: Bearer</c>.</summary>
    [Fact]
    public async Task AC_29_Tokensiz_gRPC_unauthenticated()
    {
        using var channel = ServiceTokenChannel.Create(_factory, token: null);
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var call = client.CheckAvailabilityAsync(CheckRequest(Guid.NewGuid()), Deadline());
        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);

        // gRPC çerçevesi yerine HTTP/2 isteğiyle başlık doğrulanır (401 + WWW-Authenticate).
        using var http = _factory.CreateClient();
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/kirala.availability.v1.AvailabilityService/CheckAvailability")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent([]),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    /// <summary>AC-30: <c>aud=availability-api</c> + <c>role=service</c> servis token'ı mutlu yol.</summary>
    [Fact]
    public async Task AC_30_Servis_tokeni_mutlu_yol()
    {
        var itemId = Guid.NewGuid();
        var start = Now().AddHours(1);

        using var channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.Create("booking-availability"));
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var check = await client.CheckAvailabilityAsync(
            CheckRequest(itemId, start, start.AddHours(1)),
            Deadline());
        Assert.True(check.Available);

        var created = await client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId.ToString(),
                Period = NewPeriod(start, start.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        Assert.NotEmpty(created.HoldId);

        await using var db = fixture.CreateDbContext();
        var stored = await db.Holds
            .AsNoTracking()
            .SingleAsync(candidate => candidate.ItemId == itemId);

        Assert.Equal(HoldStatus.Held, stored.Status);
        Assert.Equal(Guid.Parse(created.HoldId), stored.Id);
    }

    /// <summary>AC-30 sınır biçimleri: <c>aud</c> dizi ve <c>realm_access.roles</c> boşluklu string.</summary>
    [Fact]
    public async Task AC_30_Aud_dizi_ve_rol_string_kabul()
    {
        var itemId = Guid.NewGuid();
        var start = Now().AddHours(1);

        // aud dizi biçimi (["availability-api"]) + service rolü.
        using (var arrayChannel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateWithAudienceArray(
                ["availability-api"],
                "booking-availability",
                "service")))
        {
            var client = new AvailabilityService.AvailabilityServiceClient(arrayChannel);
            var check = await client.CheckAvailabilityAsync(
                CheckRequest(itemId, start, start.AddHours(1)),
                Deadline());

            Assert.True(check.Available);
        }

        // Roller tek boşluklu string ("customer service") biçiminde gelse de service kabul edilir.
        using (var roleStringChannel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateWithRoleString("customer service", "booking-availability")))
        {
            var client = new AvailabilityService.AvailabilityServiceClient(roleStringChannel);
            var created = await client.CreateHoldAsync(
                new CreateHoldRequest
                {
                    ItemId = itemId.ToString(),
                    Period = NewPeriod(start, start.AddHours(1)),
                    CustomerId = "customer-1",
                    IdempotencyKey = NewKey(),
                },
                Deadline());

            Assert.NotEmpty(created.HoldId);
        }
    }

    /// <summary>
    /// AC-31: kullanıcı token'ı (<c>aud=kirala-api</c>, <c>role=customer</c>) imzası/issuer'ı
    /// geçerli olduğu için <c>Unauthenticated</c> değil <c>PermissionDenied</c> alır; iş kuralı
    /// çalışmaz (DB'de hold oluşmaz).
    /// </summary>
    [Fact]
    public async Task AC_31_Kullanici_tokeni_permission_denied()
    {
        var itemId = Guid.NewGuid();
        var start = Now().AddHours(1);

        using var channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateWithAudience("kirala-api", Guid.NewGuid().ToString(), "customer"));
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var call = client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId.ToString(),
                Period = NewPeriod(start, start.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.PermissionDenied, exception.StatusCode);
        await AssertNoHoldAsync(itemId);
    }

    /// <summary>AC-31 sınırı: doğru audience ama <c>service</c> rolü yok → <c>PermissionDenied</c>.</summary>
    [Fact]
    public async Task AC_31_Dogru_aud_ama_rol_yok_permission_denied()
    {
        using var channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateWithRoles("booking-availability", "customer"));
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var call = client.CheckAvailabilityAsync(CheckRequest(Guid.NewGuid()), Deadline());
        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.PermissionDenied, exception.StatusCode);
    }

    /// <summary>
    /// AC-31 audience izolasyonu: <c>service</c> rolü var ama <c>aud=kirala-api</c> →
    /// <c>PermissionDenied</c>. Rol kontrolü tek başına yetmez; audience assertion'ı zorunludur.
    /// </summary>
    [Fact]
    public async Task AC_31_Service_rolu_ama_yanlis_aud_permission_denied()
    {
        using var channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateWithAudience("kirala-api", "booking-availability", "service"));
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var call = client.CheckAvailabilityAsync(CheckRequest(Guid.NewGuid()), Deadline());
        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.PermissionDenied, exception.StatusCode);
    }

    /// <summary>AC-32: süresi geçmiş token <c>Unauthenticated</c>; iş kuralı çalışmaz.</summary>
    [Fact]
    public async Task AC_32_Suresi_gecmis_unauthenticated()
    {
        var itemId = Guid.NewGuid();
        var start = Now().AddHours(1);

        using var channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateExpired("booking-availability"));
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var call = client.CreateHoldAsync(
            new CreateHoldRequest
            {
                ItemId = itemId.ToString(),
                Period = NewPeriod(start, start.AddHours(1)),
                CustomerId = "customer-1",
                IdempotencyKey = NewKey(),
            },
            Deadline());

        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);
        await AssertNoHoldAsync(itemId);
    }

    /// <summary>AC-32: yanlış anahtarla imzalanmış token <c>Unauthenticated</c>.</summary>
    [Fact]
    public async Task AC_32_Yanlis_imza_unauthenticated()
    {
        var itemId = Guid.NewGuid();

        using var channel = ServiceTokenChannel.Create(
            _factory,
            TestServiceTokens.CreateWithBadSignature("booking-availability"));
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var call = client.CheckAvailabilityAsync(CheckRequest(itemId), Deadline());
        var exception = await Assert.ThrowsAsync<RpcException>(() => call.ResponseAsync);

        Assert.Equal(StatusCode.Unauthenticated, exception.StatusCode);
        await AssertNoHoldAsync(itemId);
    }

    private async Task AssertNoHoldAsync(Guid itemId)
    {
        await using var db = fixture.CreateDbContext();

        Assert.False(await db.Holds.AsNoTracking().AnyAsync(candidate => candidate.ItemId == itemId));
    }

    private static DateTimeOffset Now() => TimeProvider.System.GetUtcNow();

    /// <summary>Test çağrıları deadline taşımak zorunda (AC-10).</summary>
    private static CallOptions Deadline() => new(
        deadline: TimeProvider.System.GetUtcNow().UtcDateTime.AddSeconds(30));

    private static CheckAvailabilityRequest CheckRequest(Guid itemId)
    {
        var start = Now().AddHours(1);

        return CheckRequest(itemId, start, start.AddHours(1));
    }

    private static CheckAvailabilityRequest CheckRequest(Guid itemId, DateTimeOffset start, DateTimeOffset end)
        => new() { ItemId = itemId.ToString(), Period = NewPeriod(start, end) };

    private static ProtoPeriod NewPeriod(DateTimeOffset start, DateTimeOffset end) => new()
    {
        Start = Timestamp.FromDateTimeOffset(start),
        End = Timestamp.FromDateTimeOffset(end),
    };

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
