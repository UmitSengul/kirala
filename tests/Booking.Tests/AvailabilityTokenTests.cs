using System.Net.Http;
using Booking.Api.Auth.Client;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Ports;
using Booking.Tests.Infrastructure;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Kirala.Contracts.Availability.V1;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booking.Tests;

/// <summary>
/// P6-C2 (AC-33): Booking'in <b>gerçek</b> gRPC kanalı (<see cref="AvailabilityGrpcChannel"/>) her
/// çağrıda <c>authorization: Bearer &lt;token&gt;</c> metadata'sı taşır; token sağlayıcı
/// <c>Availability</c> istemcisini kullanır. Kanaldan geçen istek TestServer handler'ında gözlenir.
/// <para>
/// Host sınıf başına bir kez açılır (migration maliyeti test başına ödenmez).
/// </para>
/// </summary>
[Collection("booking-db")]
public sealed class AvailabilityTokenTests(AvailabilityTokenFixture fixture)
    : IClassFixture<AvailabilityTokenFixture>
{
    private readonly AvailabilityTestHost _availability = fixture.Host;

    [Fact]
    public async Task AC_33_gRPC_metadata_bearer()
    {
        var token = AvailabilityTestHost.CreateServiceToken();
        var provider = new RecordingServiceTokenProvider(token);
        var recorder = new RecordingHandler(_availability.Server.CreateHandler());

        using var channel = _availability.CreateChannel(provider, recorder);
        var client = new AvailabilityService.AvailabilityServiceClient(channel);
        var start = TimeProvider.System.GetUtcNow().AddHours(1);

        var response = await client.CheckAvailabilityAsync(
            new CheckAvailabilityRequest
            {
                ItemId = Guid.NewGuid().ToString(),
                Period = new Period
                {
                    Start = Timestamp.FromDateTimeOffset(start),
                    End = Timestamp.FromDateTimeOffset(start.AddHours(1)),
                },
            },
            Deadline());

        Assert.True(response.Available);

        // Token sağlayıcı "Availability" istemcisiyle çağrıldı ve metadata sunucuya ulaştı.
        Assert.Equal(1, provider.Calls);
        Assert.Equal(AvailabilityGrpcChannel.ClientName, provider.LastClientName);
        Assert.Equal(1, recorder.Requests);
        Assert.Equal("Bearer " + token, recorder.Authorization);
    }

    /// <summary>
    /// §2.2: sunucu token'ı reddederse gRPC <c>Unauthenticated</c> döner ve mevcut eşleme bunu
    /// <see cref="HoldOutcome.Unavailable"/>'a çevirir; sözleşme değişmez.
    /// </summary>
    [Fact]
    public async Task AC_33_Reddedilen_token_gateway_unavailable()
    {
        // Geçersiz (imzasız) token: sunucu Unauthenticated döner; Booking'in mevcut eşlemesi
        // bunu Unavailable'a çevirir (paket §2.2; müşteri sözleşmesi değişmez).
        var provider = new BookingApiFactoryPaymentExtensions.FixedServiceTokenProvider("invalid.jwt.value");

        using var channel = _availability.CreateChannel(provider);
        var gateway = new AvailabilityGrpcGateway(
            channel,
            TimeProvider.System,
            NullLogger<AvailabilityGrpcGateway>.Instance);
        var start = TimeProvider.System.GetUtcNow().AddDays(1);

        var outcome = await gateway.CreateHoldAsync(
            Guid.NewGuid(),
            start,
            start.AddHours(1),
            Guid.NewGuid(),
            Guid.NewGuid().ToString("N"));

        Assert.IsType<HoldOutcome.Unavailable>(outcome);
    }

    /// <summary>
    /// §2.2: token hiç alınamazsa (Keycloak down/yanlış secret) gRPC çağrısı yapılamaz; gateway
    /// bunu mevcut sözleşmeyle <see cref="HoldOutcome.Unavailable"/>'a eşler (müşteri 503 görür).
    /// </summary>
    [Fact]
    public async Task AC_33_Token_alinamazsa_gateway_unavailable()
    {
        using var channel = _availability.CreateChannel(new ThrowingServiceTokenProvider());
        var gateway = new AvailabilityGrpcGateway(
            channel,
            TimeProvider.System,
            NullLogger<AvailabilityGrpcGateway>.Instance);
        var start = TimeProvider.System.GetUtcNow().AddDays(1);

        var outcome = await gateway.CreateHoldAsync(
            Guid.NewGuid(),
            start,
            start.AddHours(1),
            Guid.NewGuid(),
            Guid.NewGuid().ToString("N"));

        Assert.IsType<HoldOutcome.Unavailable>(outcome);
    }

    private static CallOptions Deadline() => new(
        deadline: TimeProvider.System.GetUtcNow().UtcDateTime.AddSeconds(30));

    private sealed class RecordingServiceTokenProvider(string token) : IServiceTokenProvider
    {
        public int Calls { get; private set; }

        public string? LastClientName { get; private set; }

        public Task<string> GetTokenAsync(string clientName, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastClientName = clientName;

            return Task.FromResult(token);
        }
    }

    private sealed class ThrowingServiceTokenProvider : IServiceTokenProvider
    {
        public Task<string> GetTokenAsync(string clientName, CancellationToken cancellationToken = default)
            => throw new ServiceTokenUnavailableException("test: token endpoint erişilemedi");
    }

    private sealed class RecordingHandler(HttpMessageHandler innerHandler) : DelegatingHandler(innerHandler)
    {
        public int Requests { get; private set; }

        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests++;

            if (request.Headers.TryGetValues("authorization", out var values))
            {
                Authorization = values.Single();
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}

/// <summary>AC-33 sınıf fikstürü: gerçek Availability host'u bir kez açılır (migration maliyeti).</summary>
public sealed class AvailabilityTokenFixture : IAsyncLifetime
{
    public AvailabilityTestHost Host { get; private set; } = null!;

    public async Task InitializeAsync() => Host = await AvailabilityTestHost.StartAsync();

    public async Task DisposeAsync() => await Host.DisposeAsync();
}
