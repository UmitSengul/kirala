using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

namespace Kirala.Auth;

/// <summary>
/// D-P6C-1: JwtBearer + Keycloak JWKS, RS256, kimlik <c>sub</c>. Test host'u
/// <c>Auth:TestSigningKeyPem</c> ile kendi public anahtarını verir; üretimde bu anahtar yasaktır.
/// Booking (<c>customer</c>) ve Payment (<c>service</c>) aynı doğrulama yolunu kullanır.
/// </summary>
public static class AuthSetup
{
    /// <summary>Test token'larının <c>kid</c> değeri; <see cref="AuthOptions.TestSigningKeyPem"/> ile eşleşir.</summary>
    public const string TestKeyId = "kirala-test";

    /// <summary>
    /// Ortak JWT doğrulamasını kaydeder. Varsayılan <c>customer</c> politikası her zaman eklenir;
    /// çağıran servis kendi politikalarını (<c>service</c>) <paramref name="policies"/> ile ekler.
    /// </summary>
    public static IServiceCollection AddKiralaAuth(
        this IServiceCollection services,
        Action<AuthorizationOptions>? policies = null)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Yapılandırma host kurulurken değil, options çözülürken okunur: WebApplicationFactory
        // in-memory kaynakları ancak host build edildikten sonra görünür (ConnectionStrings ile aynı desen).
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IConfiguration, IHostEnvironment, ILoggerFactory>(ConfigureJwtBearer);

        services.AddAuthorization(options =>
        {
            options.AddPolicy(
                AuthPolicies.Customer,
                policy => policy
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => AuthClaims.HasRole(context.User, AuthRoles.Customer)));

            policies?.Invoke(options);
        });

        return services;
    }

    /// <summary>Startup doğrulaması: eksik issuer/audience ve üretimde test anahtarı host'u durdurur.</summary>
    public static void ValidateConfiguration(IConfiguration configuration, IHostEnvironment environment)
        => AuthOptions.Read(configuration, environment);

    private static void ConfigureJwtBearer(
        JwtBearerOptions options,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILoggerFactory loggerFactory)
    {
        var auth = AuthOptions.Read(configuration, environment);

        // Keycloak claim adları ("sub", "realm_access.roles") olduğu gibi okunur.
        options.MapInboundClaims = false;
        options.RequireHttpsMetadata = false;
        options.AutomaticRefreshInterval = TimeSpan.FromMinutes(5);
        options.Audience = auth.Audience;

        var parameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            // D-P6-6 rev 3: iç issuer (konteyner) ve dış issuer (tarayıcı/smoke) aynı realm'in
            // token'larıdır; imza anahtarları ortaktır, yalnız `iss` metni farklıdır.
            ValidIssuers = auth.Issuers,
            ValidateAudience = true,
            ValidAudience = auth.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            // Sınır değeri: 1 sn geçmiş token reddedilir (AC-2).
            ClockSkew = TimeSpan.Zero,
            NameClaimType = AuthClaims.Subject,
        };

        if (!string.IsNullOrWhiteSpace(auth.TestSigningKeyPem))
        {
            // Test modu: JWKS çağrısı yok; public anahtar doğrudan doğrular (RS256 gerçek imza yolu).
            parameters.IssuerSigningKey = CreateSigningKey(auth.TestSigningKeyPem);
        }
        else
        {
            // Üretim: discovery + JWKS; anahtarlar 5 dk'da bir yenilenir (D-P6-1).
            options.Authority = auth.Issuer;

            // P12-A (D-P12A-3): `Auth:CaPath` verildiyse discovery/JWKS hattı yalnız dev CA'ya
            // güvenir; sistem kökleri ve insecure fallback yoktur. CA yok/bozuksa handler yine
            // kurulur, istek başarısız olur (401) ve olay bir kez loglanır.
            if (!string.IsNullOrWhiteSpace(auth.CaPath))
            {
                options.BackchannelHttpHandler = DevCaTrust.CreateHandler(
                    auth.CaPath,
                    loggerFactory.CreateLogger("Kirala.Auth.DevCaTrust"));
            }
        }

        options.TokenValidationParameters = parameters;
        options.Events = new JwtBearerEvents
        {
            OnChallenge = AuthEvents.ChallengeAsync,
            OnForbidden = AuthEvents.ForbiddenAsync,
        };
    }

    private static RsaSecurityKey CreateSigningKey(string publicKeyPem)
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(publicKeyPem);

        return new RsaSecurityKey(rsa) { KeyId = TestKeyId };
    }
}
