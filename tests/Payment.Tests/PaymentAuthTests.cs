using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Kirala.Auth;
using Microsoft.EntityFrameworkCore;
using Payment.Tests.Infrastructure;

namespace Payment.Tests;

/// <summary>
/// P6-C1 (D-P6C-3/6/9): Payment gelen kimlik. Token yok → 401 auth.unauthenticated;
/// servis token'ı (aud=payment-api, rol=service) mutlu yol; kullanıcı token'ı → 403 auth.forbidden;
/// süresi geçmiş/yanlış imza → 401 auth.invalid_token. Test token'ları gerçek RS256 imzası taşır.
/// </summary>
[Collection("payment-db")]
public class PaymentAuthTests(PaymentFixture fixture)
{
    private static readonly string[] ProblemFields = ["code", "status", "title", "traceId", "type"];

    /// <summary>AC-19: /health tokensız 200 (probe/healthcheck kırılmaz).</summary>
    [Fact]
    public async Task AC_19_Health_anonim_200()
    {
        using var factory = fixture.CreateFactory(anonymous: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>AC-20: POST authorize tokensız → 401 auth.unauthenticated + WWW-Authenticate.</summary>
    [Fact]
    public async Task AC_20_Authorize_tokensiz_401()
        => await AssertUnauthorizedAsync(HttpMethod.Post, "/api/payments/authorize", withBody: true);

    /// <summary>AC-20: GET {id} tokensız → 401.</summary>
    [Fact]
    public async Task AC_20_Get_tokensiz_401()
        => await AssertUnauthorizedAsync(HttpMethod.Get, $"/api/payments/{Guid.NewGuid():D}");

    /// <summary>AC-20: capture tokensız → 401.</summary>
    [Fact]
    public async Task AC_20_Capture_tokensiz_401()
        => await AssertUnauthorizedAsync(HttpMethod.Post, $"/api/payments/{Guid.NewGuid():D}/capture");

    /// <summary>AC-20: void tokensız → 401.</summary>
    [Fact]
    public async Task AC_20_Void_tokensiz_401()
        => await AssertUnauthorizedAsync(HttpMethod.Post, $"/api/payments/{Guid.NewGuid():D}/void");

    /// <summary>AC-20: refund tokensız → 401.</summary>
    [Fact]
    public async Task AC_20_Refund_tokensiz_401()
        => await AssertUnauthorizedAsync(
            HttpMethod.Post,
            $"/api/payments/{Guid.NewGuid():D}/refund",
            withBody: true);

    /// <summary>AC-21: aud=payment-api + rol=service token'ı ile authorize 201, capture 200.</summary>
    [Fact]
    public async Task AC_21_Servis_tokeni_mutlu_yol_201_200()
    {
        using var factory = fixture.CreateFactory();
        using var client = factory.CreateClient();

        var authorizeKey = Guid.NewGuid().ToString("D");
        var authorize = await PaymentHttp.AuthorizeAsync(
            client,
            authorizeKey,
            NewAuthorizeBody(),
            simulation: "ok");

        Assert.Equal(HttpStatusCode.Created, authorize.Status);
        Assert.Equal("Authorized", PaymentHttp.Status(authorize.Body));

        var paymentId = PaymentHttp.Id(authorize.Body);
        var capture = await PaymentHttp.CaptureAsync(
            client,
            paymentId,
            Guid.NewGuid().ToString("D"),
            simulation: "ok");

        Assert.Equal(HttpStatusCode.OK, capture.Status);
        Assert.Equal("Captured", PaymentHttp.Status(capture.Body));

        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == Guid.Parse(authorizeKey)));
    }

    /// <summary>
    /// AC-21 sınır biçimleri: <c>aud</c> dizi olarak ve roller boşluklu tek string olarak da kabul edilir
    /// (spec 0010 "Sınır değerleri").
    /// </summary>
    [Fact]
    public async Task AC_21_Aud_dizi_ve_rol_bosluklu_string()
    {
        using var factory = fixture.CreateFactory(anonymous: true);
        using var client = factory.CreateClient();

        var audienceArrayToken = TestServiceTokens.CreateWithAudienceArray(
            ["kirala-api", TestServiceTokens.Audience],
            "booking-payment",
            "service");

        using var audienceArray = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/payments/authorize",
            audienceArrayToken,
            NewAuthorizeBody(),
            Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.Created, audienceArray.StatusCode);

        var roleStringToken = TestServiceTokens.CreateWithRoleString(
            "customer service",
            "booking-payment");

        using var roleString = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/payments/authorize",
            roleStringToken,
            NewAuthorizeBody(),
            Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.Created, roleString.StatusCode);
    }

    /// <summary>AC-22: kullanıcı token'ı (aud=kirala-api, rol=customer) → 403; DB'de kayıt yok.</summary>
    [Fact]
    public async Task AC_22_Kullanici_tokeni_403_ve_kayit_yok()
    {
        using var factory = fixture.CreateFactory(anonymous: true);
        using var client = factory.CreateClient();

        var userToken = TestServiceTokens.CreateWithAudience(
            "kirala-api",
            Guid.NewGuid().ToString(),
            "customer");

        var idempotencyKey = Guid.NewGuid();

        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/payments/authorize",
            userToken,
            NewAuthorizeBody(),
            idempotencyKey.ToString("D"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var problem = await ReadJsonAsync(response);

        Assert.Equal(AuthErrors.Forbidden, problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(403, problem.RootElement.GetProperty("status").GetInt32());

        // D-P6C-2 mutasyon kapısı: rolü `service` olsa bile aud=kirala-api taşıyan token 403 alır;
        // audience kontrolü kaldırılırsa bu istek 201'e döner (AC-22 kırmızı).
        var serviceRoleWrongAudience = TestServiceTokens.CreateWithAudience(
            "kirala-api",
            "booking-payment-other",
            "service");
        var wrongAudienceKey = Guid.NewGuid();

        using var wrongAudience = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/payments/authorize",
            serviceRoleWrongAudience,
            NewAuthorizeBody(),
            wrongAudienceKey.ToString("D"));

        Assert.Equal(HttpStatusCode.Forbidden, wrongAudience.StatusCode);

        using var wrongAudienceProblem = await ReadJsonAsync(wrongAudience);

        Assert.Equal(
            AuthErrors.Forbidden,
            wrongAudienceProblem.RootElement.GetProperty("code").GetString());

        // İş kuralı çalışmadı: 403 gövde/simülasyon okunmadan döndü, DB'ye yazılmadı.
        await using var db = fixture.CreateDbContext();
        Assert.Equal(0, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == idempotencyKey));
        Assert.Equal(0, await db.Payments.CountAsync(candidate => candidate.IdempotencyKey == wrongAudienceKey));
    }

    /// <summary>AC-23: süresi geçmiş token → 401 auth.invalid_token.</summary>
    [Fact]
    public async Task AC_23_Suresi_gecmis_invalid_token()
        => await AssertInvalidTokenAsync(TestServiceTokens.CreateExpired("booking-payment", "service"));

    /// <summary>AC-23: yanlış anahtarla imzalanmış token → 401 auth.invalid_token.</summary>
    [Fact]
    public async Task AC_23_Yanlis_imza_invalid_token()
        => await AssertInvalidTokenAsync(TestServiceTokens.CreateWithBadSignature("booking-payment", "service"));

    private async Task AssertUnauthorizedAsync(HttpMethod method, string path, bool withBody = false)
    {
        using var factory = fixture.CreateFactory(anonymous: true);
        using var client = factory.CreateClient();

        using var response = await SendAsync(
            client,
            method,
            path,
            token: null,
            withBody ? NewAuthorizeBody() : null,
            idempotencyKey: Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");

        using var problem = await ReadJsonAsync(response);
        var root = problem.RootElement;

        Assert.Equal(AuthErrors.Unauthenticated, root.GetProperty("code").GetString());
        Assert.Equal(401, root.GetProperty("status").GetInt32());
        Assert.Equal(AuthErrors.Unauthenticated, root.GetProperty("title").GetString());

        foreach (var field in ProblemFields)
        {
            Assert.True(root.TryGetProperty(field, out _), $"problem gövdesinde '{field}' yok");
        }

        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
    }

    private async Task AssertInvalidTokenAsync(string token)
    {
        using var factory = fixture.CreateFactory(anonymous: true);
        using var client = factory.CreateClient();

        using var response = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/payments/authorize",
            token,
            NewAuthorizeBody(),
            Guid.NewGuid().ToString("D"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");

        using var problem = await ReadJsonAsync(response);

        Assert.Equal(AuthErrors.InvalidToken, problem.RootElement.GetProperty("code").GetString());
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        object? body,
        string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(method, path);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(body);
        }

        return await client.SendAsync(request);
    }

    private static object NewAuthorizeBody() => new
    {
        bookingId = Guid.NewGuid(),
        customerId = Guid.NewGuid(),
        amount = 45.00m,
        currency = "EUR",
    };

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync());
}
