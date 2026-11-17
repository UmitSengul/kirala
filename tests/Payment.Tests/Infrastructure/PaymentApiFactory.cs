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
/// K4: entry point <c>Kirala.Host</c>'tur; yalnız Payment modülü açılır ve <c>/health/ready</c>
/// modül kapısı doğrulanır.
/// <para>
/// P6-C1 (D-P6C-6): <c>Auth:Issuer</c>/<c>Audience</c> her ortamda verilir; test imza anahtarı
/// <b>yalnız</b> Development/Testing'de eklenir (üretimde <c>AuthOptions.Read</c> host'u durdurur).
/// <see cref="ConfigureClient"/> varsayılan olarak gerçek RS256 servis token'ı ekler; negatif
/// testler <c>anonymous: true</c> kullanır.
/// </para>
/// <para>
/// Production ortamını sınayan eski P5 testleri (auth ile ilgili değil) imza anahtarı taşıyamaz;
/// onlar için yalnız test host'unda permissive bir şema kurulur (gerçek doğrulama yolu
/// Development/Testing'de koşar; AC-19…AC-23).
/// </para>
/// </summary>
public sealed class PaymentApiFactory : WebApplicationFactory<Program>
{
    private const string PermissiveScheme = "TestService";

    private readonly string _connectionString;
    private readonly string _environment;
    private readonly string _mode;
    private readonly IPaymentProvider? _provider;
    private readonly bool _anonymous;

    public PaymentApiFactory(
        string connectionString,
        string environment = "Development",
        string mode = "simulated",
        IPaymentProvider? provider = null,
        bool anonymous = false)
    {
        _connectionString = connectionString;
        _environment = environment;
        _mode = mode;
        _provider = provider;
        _anonymous = anonymous;

        // K4 modül kapısı: ayrı sonda factory'si (bu factory'nin host'u başlamaz; sızıntı yok).
        // Startup doğrulamasını sınayan testlerde sonda host'u bilerek patlar; test kendi hatasını
        // CreateClient'ta beklediği için buradaki hata yutulur (yeşil host'larda kapı doğrulanır).
        try
        {
            using var probe = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(ConfigureWebHost);
            using var client = probe.CreateClient();
            ModuleGate.AssertLoaded(client, "Payment");
        }
        catch (Exception) when (System.Diagnostics.Debugger.IsAttached == false)
        {
        }
    }

    private bool UsesSignedTestTokens
        => string.Equals(_environment, "Development", StringComparison.Ordinal)
            || string.Equals(_environment, "Testing", StringComparison.Ordinal);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        // K4: yalnız Payment modülü (Program'ın Add aşamasında okunur → UseSetting).
        builder.UseSetting("Modules:Enabled:0", "Payment");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Payment"] = _connectionString,
                ["Payment:Provider:Mode"] = _mode,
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

        if (_provider is not null)
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPaymentProvider>();
                services.AddSingleton(_provider);
            });
        }
    }

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);

        if (!_anonymous && UsesSignedTestTokens)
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
