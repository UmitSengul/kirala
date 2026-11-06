using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Booking.Api.Auth.Client;
using Booking.Api.Booking;
using Booking.Api.Booking.Ports;
using Booking.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booking.Tests;

/// <summary>
/// P6-C1 (D-P6C-4/5/6): Booking giden servis kimliği. Token sağlayıcısı gerçek HttpClient +
/// fake token endpoint + <see cref="FakeTimeProvider"/> ile sınanır; Booking→Payment çağrısında
/// başlığın taşındığı gerçek istemci hattıyla doğrulanır.
/// </summary>
[Collection("booking-db")]
public sealed class ServiceTokenTests(BookingFixture fixture)
{
    private const string ClientName = "Payment";
    private const string Secret = "super-secret-value";

    /// <summary>AC-24: giden Payment isteği sağlayıcıdan gelen Bearer token'ı taşır.</summary>
    [Fact]
    public async Task AC_24_Payment_isteginde_bearer_basligi()
    {
        var record = new RecordingPaymentHandler();

        using var factory = CreateRealPaymentFactory(
            () => record,
            new BookingApiFactoryPaymentExtensions.FixedServiceTokenProvider("stub-token"));

        var gateway = factory.Services.GetRequiredService<IPaymentGateway>();

        var outcome = await gateway.AuthorizeAsync(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new Money(45.00m, "EUR"),
            Guid.NewGuid().ToString("D"));

        Assert.IsType<PaymentOutcome.Authorized>(outcome);
        Assert.NotNull(record.Authorization);
        Assert.Equal("Bearer", record.Authorization!.Scheme);
        Assert.Equal("stub-token", record.Authorization.Parameter);
    }

    /// <summary>AC-25(a): iki ardışık çağrı tek token fetch eder.</summary>
    [Fact]
    public async Task AC_25_Cache_tek_fetch()
    {
        var clock = new FakeTimeProvider(BookingFixture.Now);
        var handler = new TokenEndpointHandler(_ => TokenResponse("token-1", 300));
        var provider = CreateProvider(handler, clock);

        var first = await provider.GetTokenAsync(ClientName);
        var second = await provider.GetTokenAsync(ClientName);

        Assert.Equal("token-1", first);
        Assert.Equal(first, second);
        Assert.Equal(1, handler.Calls);
    }

    /// <summary>AC-25(b): exp-61 sn'de cache, exp-59 sn'de yenile (sınır değer).</summary>
    [Fact]
    public async Task AC_25_Exp_minus_60_yenile()
    {
        var clock = new FakeTimeProvider(BookingFixture.Now);
        var handler = new TokenEndpointHandler(
            call => TokenResponse($"token-{call}", 300));
        var provider = CreateProvider(handler, clock);

        Assert.Equal("token-1", await provider.GetTokenAsync(ClientName));

        // exp-61 sn: yenileme eşiğinin (exp-60) altında değil → cache.
        clock.Advance(TimeSpan.FromSeconds(239));
        Assert.Equal("token-1", await provider.GetTokenAsync(ClientName));
        Assert.Equal(1, handler.Calls);

        // exp-59 sn: yenileme eşiği geçildi → yeni fetch.
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("token-2", await provider.GetTokenAsync(ClientName));
        Assert.Equal(2, handler.Calls);
    }

    /// <summary>AC-25(c): 10 eşzamanlı çağrı tek fetch paylaşır.</summary>
    [Fact]
    public async Task AC_25_Eszamanli_tek_ucus()
    {
        var clock = new FakeTimeProvider(BookingFixture.Now);
        var handler = new TokenEndpointHandler(_ => TokenResponse("token-1", 300));
        var provider = CreateProvider(handler, clock);

        var tokens = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(_ => provider.GetTokenAsync(ClientName)));

        Assert.All(tokens, token => Assert.Equal("token-1", token));
        Assert.Equal(1, handler.Calls);
    }

    /// <summary>AC-25(d): fetch hatası cache'lenmez; sonraki çağrı yeniden dener.</summary>
    [Fact]
    public async Task AC_25_Hata_sonrasi_yeniden_dener()
    {
        var clock = new FakeTimeProvider(BookingFixture.Now);
        var handler = new TokenEndpointHandler(
            call => call == 1
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : TokenResponse("token-after-error", 300));
        var provider = CreateProvider(handler, clock);

        await Assert.ThrowsAsync<ServiceTokenUnavailableException>(
            () => provider.GetTokenAsync(ClientName));

        Assert.Equal("token-after-error", await provider.GetTokenAsync(ClientName));
        Assert.Equal(2, handler.Calls);
    }

    /// <summary>
    /// AC-26: token endpoint 5xx → Booking 503 payment.unavailable; log'da auth.token_unavailable;
    /// token/secret loglanmaz.
    /// </summary>
    [Fact]
    public async Task AC_26_Token_hatasi_payment_unavailable_503()
    {
        var logs = new CapturingLoggerProvider();

        var tokenEndpoint = new TokenEndpointHandler(
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var provider = CreateProvider(tokenEndpoint, TimeProvider.System);

        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var itemId = catalog.AddItem();
        var start = BookingFixture.Now.AddHours(1);

        using var factory = CreateRealPaymentFactory(
                primaryHandler: null,
                tokenProvider: provider,
                catalog: catalog,
                availability: availability)
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddProvider(logs);
            }));

        using var client = factory.CreateClient();

        using var response = await client.SendAsync(BookingHttp.Create(
            "DE",
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, start.AddHours(2))));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var problem = await BookingHttp.ReadJsonAsync(response);

        Assert.Equal(BookingErrors.PaymentUnavailable, BookingHttp.Code(problem));
        Assert.Equal(1, tokenEndpoint.Calls);

        var logged = logs.Join();
        Assert.Contains("auth.token_unavailable", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, logged, StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> CreateRealPaymentFactory(
        Func<HttpMessageHandler>? primaryHandler = null,
        IServiceTokenProvider? tokenProvider = null,
        FakeCatalog? catalog = null,
        FakeAvailability? availability = null)
        => new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, timeProvider: fixture.CreateClock())
            .WithRealPayment(
                "http://payment.test",
                primaryHandler,
                tokenProvider: tokenProvider);

    private static KeycloakServiceTokenProvider CreateProvider(
        HttpMessageHandler handler,
        TimeProvider timeProvider)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:ServiceClients:Payment:ClientId"] = "booking-payment",
                ["Auth:ServiceClients:Payment:ClientSecret"] = Secret,
                ["Auth:ServiceClients:Payment:TokenUrl"] = "http://keycloak.test/token",
            })
            .Build();

        return new KeycloakServiceTokenProvider(
            new SingleHttpClientFactory(handler),
            configuration,
            timeProvider,
            NullLogger<KeycloakServiceTokenProvider>.Instance);
    }

    private static HttpResponseMessage TokenResponse(string token, int expiresIn)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { access_token = token, expires_in = expiresIn }),
                Encoding.UTF8,
                "application/json"),
        };

    private sealed class SingleHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(2) };
    }

    private sealed class TokenEndpointHandler(Func<int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(respond(Interlocked.Increment(ref _calls)));
    }

    private sealed class RecordingPaymentHandler : HttpMessageHandler
    {
        public AuthenticationHeaderValue? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new { id = Guid.NewGuid() }),
                    Encoding.UTF8,
                    "application/json"),
            });
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly List<string> _messages = [];
        private readonly object _gate = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public string Join()
        {
            lock (_gate)
            {
                return string.Join(Environment.NewLine, _messages);
            }
        }

        public void Dispose()
        {
        }

        private void Add(string message)
        {
            lock (_gate)
            {
                _messages.Add(message);
            }
        }

        private sealed class CapturingLogger(CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
                => owner.Add(formatter(state, exception));
        }
    }
}
