using System.Security.Claims;
using System.Text.Encodings.Web;
using Kirala.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Payment.Api.Providers;

namespace Payment.Tests.Infrastructure;

/// <summary>
/// Payment HTTP yüzeyi test host'u: veritabanı geçici DB'ye, ortam/mod açıkça verilir.
/// <para>
/// P6-C1 (D-P6C-6): <c>Auth:Issuer</c>/<c>Audience</c> her ortamda verilir; test imza anahtarı
/// <b>yalnız</b> Development/Testing'de eklenir (üretimde <c>AuthOptions.Read</c> host'u durdurur;
/// P5 startup hatalarının mesajı maskelenmez). <see cref="CreateDefaultClient"/> varsayılan olarak
/// gerçek RS256 servis token'ı ekler; negatif testler <c>anonymous: true</c> kullanır.
/// </para>
/// <para>
/// Production ortamını sınayan eski P5 testleri (auth ile ilgili değil) imza anahtarı taşıyamaz;
/// onlar için yalnız test host'unda permissive bir şema kurulur (gerçek doğrulama yolu
/// Development/Testing'de koşar; AC-19…AC-23).
/// </para>
/// </summary>
public sealed class PaymentApiFactory(
    string connectionString,
    string environment = "Development",
    string mode = "simulated",
    IPaymentProvider? provider = null,
    bool anonymous = false) : WebApplicationFactory<Program>
{
    private const string PermissiveScheme = "TestService";

    private bool UsesSignedTestTokens
        => string.Equals(environment, "Development", StringComparison.Ordinal)
            || string.Equals(environment, "Testing", StringComparison.Ordinal);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Payment"] = connectionString,
                ["Payment:Provider:Mode"] = mode,
                // Test host'larında arka plan işleri çalışmaz; testler RunOnceAsync çağırır.
                ["Outbox:Enabled"] = "false",
                // P6-C1: issuer/audience her ortamda; test anahtarı yalnız Development/Testing.
                ["Auth:Issuer"] = TestServiceTokens.Issuer,
                ["Auth:Audience"] = TestServiceTokens.Audience,
            };

            if (UsesSignedTestTokens)
            {
                settings["Auth:TestSigningKeyPem"] = TestServiceTokens.PublicKeyPem;
            }

            configuration.AddInMemoryCollection(settings);
        });

        if (!UsesSignedTestTokens)
        {
            // Production ortamındaki eski P5 testleri auth'un konusu değil; test anahtarı
            // üretimde yasak olduğu için yalnız bu host'ta permissive şema kurulur.
            builder.ConfigureTestServices(services =>
                services
                    .AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = PermissiveScheme;
                        options.DefaultChallengeScheme = PermissiveScheme;
                        options.DefaultScheme = PermissiveScheme;
                    })
                    .AddScheme<AuthenticationSchemeOptions, PermissiveServiceAuthHandler>(
                        PermissiveScheme,
                        _ => { }));
        }

        if (provider is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPaymentProvider>();
                services.AddSingleton(provider);
            });
        }
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);

        if (!anonymous && UsesSignedTestTokens)
        {
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue(
                    "Bearer",
                    TestServiceTokens.Create("booking-payment"));
        }
    }

    private sealed class PermissiveServiceAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [
                    new Claim(AuthClaims.Subject, Guid.NewGuid().ToString()),
                    new Claim(AuthClaims.RealmRoles, AuthRoles.Service),
                    new Claim("aud", TestServiceTokens.Audience),
                ],
                Scheme.Name);

            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);

            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
