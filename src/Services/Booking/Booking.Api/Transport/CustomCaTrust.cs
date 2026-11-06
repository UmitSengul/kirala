using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Transport;

/// <summary>
/// P8-A/P8-B (D-P8B-3): Booking'in iç TLS istemcileri için özel CA güveni. P8-A'da
/// <c>AvailabilityGrpcChannel</c> içinde duran zincir doğrulaması buraya çıkarıldı; gRPC ve HTTP
/// aynı politikayı kullanır: zincir <b>yalnız</b> verilen CA köküne dayanır
/// (<see cref="X509ChainTrustMode.CustomRootTrust"/>), sistem köklerine güvenilmez; sertifika
/// yokluğu ve name-mismatch kesin reddedilir.
/// <para>
/// CA dosyası yok/boş/bozuksa yükleme <b>hata fırlatmaz</b> (D-P8-4): çağıranın doğrulaması
/// reddeder, ilk çağrı mevcut <c>unavailable</c> eşlemesine düşer ve olay bir kez loglanır.
/// </para>
/// </summary>
public static class CustomCaTrust
{
    // Olay adı başına bir kez: kanal/handler singleton olduğundan çağrı başına gürültü olmaz.
    private static readonly ConcurrentDictionary<string, byte> LoggedEvents = new(StringComparer.Ordinal);

    /// <summary>
    /// PEM dosyasındaki kök sertifikaları yükler. Dosya yoksa <paramref name="caMissingEvent"/>,
    /// boş/bozuksa <paramref name="caInvalidEvent"/> bir kez loglanır; hata fırlatılmaz.
    /// </summary>
    public static X509Certificate2Collection? LoadRootCa(
        string caPath,
        string caMissingEvent,
        string caInvalidEvent,
        ILogger? logger = null)
    {
        // Boş yol da "CA yok" sayılır: kayıt/kanal kurulumu patlamaz (D-P8-4); çağrı reddedilir.
        if (string.IsNullOrWhiteSpace(caPath))
        {
            LogOnce(logger, caMissingEvent, caPath);
            return null;
        }

        try
        {
            if (!File.Exists(caPath))
            {
                LogOnce(logger, caMissingEvent, caPath);
                return null;
            }

            var pem = File.ReadAllText(caPath);
            if (string.IsNullOrWhiteSpace(pem))
            {
                LogOnce(logger, caInvalidEvent, caPath);
                return null;
            }

            var roots = new X509Certificate2Collection();
            roots.ImportFromPem(pem);

            if (roots.Count == 0)
            {
                LogOnce(logger, caInvalidEvent, caPath);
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
            LogOnce(logger, caInvalidEvent, caPath, exception);
            return null;
        }
    }

    /// <summary>
    /// Zinciri <paramref name="roots"/> ile kurar; sistem depolarına veya ağa (CRL/OCSP) düşmez.
    /// Name-mismatch veya sertifika yokluğu kesin rettir (sistem zinciri hataları beklenendir).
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
