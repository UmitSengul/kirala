using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Kirala.Auth;

/// <summary>
/// P12-A (D-P12A-3): JwtBearer discovery/JWKS hattı için özel dev CA güveni. Politika Booking'deki
/// <c>Transport/CustomCaTrust</c> ile aynıdır (bilinçli kopya, borç #47): zincir <b>yalnız</b> verilen
/// CA köküne dayanır (<see cref="X509ChainTrustMode.CustomRootTrust"/>), sistem köklerine güvenilmez,
/// revocation (CRL/OCSP) yoktur ve name-mismatch kesin reddedilir.
/// <para>
/// CA dosyası yok/boş/bozuksa handler yine kurulur ama doğrulama callback'i her el sıkışmayı
/// reddeder: istek başarısız olur, <b>insecure'e düşülmez</b>. Log'da CA içeriği değil yalnız yolu
/// yazılır. Test host'ları <c>Auth:CaPath</c> vermediğinde bu sınıf hiç kullanılmaz.
/// </para>
/// </summary>
public static class DevCaTrust
{
    /// <summary>CA dosyası yokken bir kez loglanır; değer yalnız yoldur.</summary>
    public const string CaMissingEvent = "auth.tls.ca_missing";

    /// <summary>CA dosyası boş/bozukken bir kez loglanır; değer yalnız yoldur.</summary>
    public const string CaInvalidEvent = "auth.tls.ca_invalid";

    /// <summary>Zincir verilen CA'ya dayanmadığında bir kez loglanır (CA içeriği yazılmaz).</summary>
    public const string HandshakeFailedEvent = "auth.tls.handshake_failed";

    // Olay adı başına bir kez: seçenekler tekil kurulur, çağrı başına log gürültüsü olmaz.
    private static readonly ConcurrentDictionary<string, byte> LoggedEvents = new(StringComparer.Ordinal);

    /// <summary>
    /// Yalnız <paramref name="caPath"/> PEM'indeki köklere güvenen bir <see cref="SocketsHttpHandler"/>
    /// üretir. Dosya yok/bozuksa hata fırlatılmaz; doğrulama callback'i tüm el sıkışmaları reddeder.
    /// </summary>
    public static SocketsHttpHandler CreateHandler(string caPath, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caPath);

        var roots = LoadRootCa(caPath, logger);

        var handler = new SocketsHttpHandler();
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
        {
            if (roots is null)
            {
                // CA yok/bozuk: sistem güvenine veya insecure'e düşülmez (D-P12A-3).
                return false;
            }

            if (ValidateCertificate(roots, certificate, errors))
            {
                return true;
            }

            LogOnce(logger, HandshakeFailedEvent, caPath, errors);
            return false;
        };

        return handler;
    }

    /// <summary>
    /// PEM dosyasındaki kök sertifikaları yükler. Dosya yoksa <see cref="CaMissingEvent"/>,
    /// boş/bozuksa <see cref="CaInvalidEvent"/> bir kez loglanır; hata fırlatılmaz.
    /// </summary>
    public static X509Certificate2Collection? LoadRootCa(string caPath, ILogger? logger = null)
    {
        // Boş yol "CA yok" sayılır; seçenek okuma zaten boş yolu handler kurmadan eler.
        if (string.IsNullOrWhiteSpace(caPath))
        {
            LogOnce(logger, CaMissingEvent, caPath);
            return null;
        }

        try
        {
            if (!File.Exists(caPath))
            {
                LogOnce(logger, CaMissingEvent, caPath);
                return null;
            }

            var pem = File.ReadAllText(caPath);
            if (string.IsNullOrWhiteSpace(pem))
            {
                LogOnce(logger, CaInvalidEvent, caPath);
                return null;
            }

            var roots = new X509Certificate2Collection();
            roots.ImportFromPem(pem);

            if (roots.Count == 0)
            {
                LogOnce(logger, CaInvalidEvent, caPath);
                return null;
            }

            return roots;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or CryptographicException
            or ArgumentException
            or NotSupportedException)
        {
            // Dosya/parola değil, yalnız yol ve istisna loglanır; CA içeriği loglanmaz.
            LogOnce(logger, CaInvalidEvent, caPath, exception);
            return null;
        }
    }

    /// <summary>
    /// Zinciri <paramref name="roots"/> ile kurar; sistem depolarına veya ağa (CRL/OCSP) düşmez.
    /// Name-mismatch veya sertifika yokluğu kesin rettir.
    /// </summary>
    public static bool ValidateCertificate(
        X509Certificate2Collection roots,
        X509Certificate? certificate,
        SslPolicyErrors errors)
    {
        ArgumentNullException.ThrowIfNull(roots);

        if (certificate is not X509Certificate2 leaf
            || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable)
            || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            return false;
        }

        try
        {
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            // Dev CA'da CRL/OCSP yok; sistem depolarına veya ağa düşme yok.
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

            return chain.Build(leaf);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Olay adı başına en fazla bir uyarı; <paramref name="exception"/> isteğe bağlıdır.</summary>
    public static void LogOnce(
        ILogger? logger,
        string eventName,
        string caPath,
        Exception? exception = null)
    {
        if (logger is null || !LoggedEvents.TryAdd(eventName, 0))
        {
            return;
        }

        if (exception is null)
        {
            logger.LogWarning("{TlsEvent}: CA {CaPath}", eventName, caPath);
        }
        else
        {
            logger.LogWarning(exception, "{TlsEvent}: CA {CaPath}", eventName, caPath);
        }
    }

    /// <summary>
    /// TLS el sıkışması reddedildiğinde bir kez loglanır. <paramref name="errors"/> içinde sistem
    /// zinciri hatası normaldir (özel CA sistemde yok); sertifika içeriği loglanmaz.
    /// </summary>
    public static void LogOnce(
        ILogger? logger,
        string eventName,
        string caPath,
        SslPolicyErrors errors)
    {
        if (logger is null || !LoggedEvents.TryAdd(eventName, 0))
        {
            return;
        }

        logger.LogWarning(
            "{TlsEvent}: CA {CaPath} sslErrors={SslPolicyErrors}",
            eventName,
            caPath,
            errors);
    }
}
