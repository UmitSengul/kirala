using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Kirala.Auth;

/// <summary>
/// P13 (D-P13-2/4): Availability ve Payment'ın HTTPS endpoint'lerinde istemci sertifikası doğrulaması.
/// Zincir <b>yalnız</b> <c>Mtls:CaPath</c> dev CA'sına dayanır (<see cref="X509ChainTrustMode.CustomRootTrust"/>),
/// sistem köklerine güvenilmez, revocation (CRL/OCSP) yoktur; istemci sertifikasında
/// <c>clientAuth</c> EKU'su (<c>1.3.6.1.5.5.7.3.2</c>) <b>zorunludur</b>.
/// <para>
/// CA dosyası yok/bozuk/yanlışsa <see cref="DevCaTrust.LoadRootCa"/> <c>null</c> döner ve her el
/// sıkışması reddedilir (fail-closed); startup çökmez, insecure'e düşülmez. Log'da sertifika içeriği
/// değil yalnız CA yolu ve olay adı bulunur. <c>Mtls:Enabled</c> kapalıyken bu sınıf hiç kullanılmaz
/// (test host'ları ve laptop dev davranışı değişmez).
/// </para>
/// </summary>
public static class MtlsServer
{
    /// <summary>İstemci kimliği için zorunlu EKU (TLS Web Client Authentication).</summary>
    public const string ClientAuthEkuOid = "1.3.6.1.5.5.7.3.2";

    /// <summary>EKU uzantısı OID'i (<c>2.5.29.37</c>).</summary>
    private const string ExtendedKeyUsageOid = "2.5.29.37";

    /// <summary>Zincir/EKU doğrulaması başarısız: bir kez loglanır (sertifika içeriği yazılmaz).</summary>
    public const string ClientCertRejectedEvent = "mtls.client_cert_rejected";

    /// <summary>İstemci sertifikasında <c>clientAuth</c> EKU'su yok: bir kez loglanır.</summary>
    public const string ClientAuthEkuMissingEvent = "mtls.client_cert_eku_missing";

    private static readonly ConcurrentDictionary<string, byte> LoggedEvents = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="caPath"/>'teki dev CA'yı yükleyip istemci sertifikasını doğrular. CA her çağrıda
    /// okunur; sunucu kurulumunda CA bir kez yüklenip
    /// <see cref="ValidateClientCertificate(X509Certificate2Collection?, X509Certificate?, SslPolicyErrors, string?, ILogger?)"/>
    /// overload'u kullanılmalıdır. Hata fırlatmaz; CA yok/bozuksa <c>false</c> (fail-closed).
    /// </summary>
    public static bool ValidateClientCertificate(
        string caPath,
        X509Certificate? certificate,
        SslPolicyErrors errors,
        ILogger? logger = null)
    {
        var roots = DevCaTrust.LoadRootCa(caPath, logger);
        return ValidateClientCertificate(roots, certificate, errors, caPath, logger);
    }

    /// <summary>
    /// Önceden yüklenmiş <paramref name="roots"/> ile doğrular. <paramref name="roots"/> <c>null</c>
    /// (CA yok/bozuk) veya istemci sertifikası yoksa <c>false</c>. Sıra: sertifika var mı →
    /// <c>clientAuth</c> EKU → yalnız dev CA'ya dayanan zincir.
    /// </summary>
    public static bool ValidateClientCertificate(
        X509Certificate2Collection? roots,
        X509Certificate? certificate,
        SslPolicyErrors errors,
        string? caPath = null,
        ILogger? logger = null)
    {
        if (roots is null || certificate is null)
        {
            // CA yüklenemediyse LoadRootCa zaten logladı; istemci sertifikası yoksa RequireCertificate
            // el sıkışmayı callback'e gelmeden reddeder.
            return false;
        }

        if (certificate is not X509Certificate2 leaf)
        {
            LogOnce(logger, ClientCertRejectedEvent, caPath, errors);
            return false;
        }

        if (!HasClientAuthEku(leaf))
        {
            LogOnce(logger, ClientAuthEkuMissingEvent, caPath);
            return false;
        }

        if (DevCaTrust.ValidateCertificate(roots, leaf, errors))
        {
            return true;
        }

        LogOnce(logger, ClientCertRejectedEvent, caPath, errors);
        return false;
    }

    /// <summary>
    /// Sertifikada <c>clientAuth</c> EKU'su var mı. EKU uzantısı yoksa veya yalnız başka amaçlar
    /// içeriyorsa <c>false</c>: imza amaçlı bir sertifika istemci kimliği olarak kullanılamaz.
    /// </summary>
    public static bool HasClientAuthEku(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        var extension = certificate.Extensions[ExtendedKeyUsageOid];
        if (extension is null)
        {
            return false;
        }

        var enhanced = extension as X509EnhancedKeyUsageExtension
            ?? new X509EnhancedKeyUsageExtension(extension, extension.Critical);

        foreach (var usage in enhanced.EnhancedKeyUsages)
        {
            if (string.Equals(usage.Value, ClientAuthEkuOid, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void LogOnce(
        ILogger? logger,
        string eventName,
        string? caPath,
        SslPolicyErrors? errors = null)
    {
        if (logger is null || !LoggedEvents.TryAdd(eventName, 0))
        {
            return;
        }

        if (errors is null)
        {
            logger.LogWarning("{MtlsEvent}: CA {CaPath}", eventName, caPath);
        }
        else
        {
            logger.LogWarning(
                "{MtlsEvent}: CA {CaPath} sslErrors={SslPolicyErrors}",
                eventName,
                caPath,
                errors);
        }
    }
}
