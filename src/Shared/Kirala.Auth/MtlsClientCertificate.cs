using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;

namespace Kirala.Auth;

/// <summary>
/// P13 (D-P13-3/5): iç hat mTLS istemci sertifikası (<c>booking-client</c>). Booking iki taşıyıcıya
/// (Availability gRPC kanalı + Payment HTTP handler'ı) aynı kimliği sunar; sertifika PFX (parola) veya
/// PEM (sertifika + yanındaki <c>.key</c>) olarak yüklenir.
/// <para>
/// Dosya yok/bozuk/parola yanlışsa <see cref="Load"/> hata fırlatmaz, <c>null</c> döner ve olay
/// <b>bir kez</b> loglanır (<c>booking.mtls.client_cert_missing|invalid</c>); log'da sertifika/anahtar
/// içeriği veya parola değil yalnız dosya yolu bulunur. Çağıranlar <c>null</c> durumunda insecure'e
/// düşmez: sertifikasız el sıkışma sunucuda reddedilir ve çağrı mevcut <c>unavailable</c>'a eşlenir.
/// </para>
/// </summary>
public static class MtlsClientCertificate
{
    /// <summary>Yol yok/dosya bulunamadı: bir kez loglanır; değer yalnız yoldur.</summary>
    public const string MissingEvent = "booking.mtls.client_cert_missing";

    /// <summary>Dosya bozuk/parola yanlış/özel anahtar yok: bir kez loglanır; yalnız yol yazılır.</summary>
    public const string InvalidEvent = "booking.mtls.client_cert_invalid";

    /// <summary>Ortam değişkeni adları: .NET yapılandırması <c>Mtls:ClientCertPath</c> ile eşleşir.</summary>
    public const string PathEnvironmentVariable = "Mtls__ClientCertPath";

    /// <summary>Ortam değişkeni adları: .NET yapılandırması <c>Mtls:ClientCertPassword</c> ile eşleşir.</summary>
    public const string PasswordEnvironmentVariable = "Mtls__ClientCertPassword";

    // Olay adı başına bir kez: kanal/handler singleton olduğundan çağrı başına log gürültüsü olmaz.
    private static readonly ConcurrentDictionary<string, byte> LoggedEvents = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="path"/>'teki istemci sertifikasını özel anahtarıyla yükler. PFX/P12 uzantısı
    /// PKCS#12 olarak (parola ile) okunur; diğer yollar PEM kabul edilir ve anahtar aynı adlı
    /// <c>.key</c> dosyasından alınır. Hata durumunda <c>null</c> döner; istisna fırlatmaz.
    /// </summary>
    public static X509Certificate2? Load(string? path, string? password, ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            LogOnce(logger, MissingEvent, path);
            return null;
        }

        try
        {
            if (!File.Exists(path))
            {
                LogOnce(logger, MissingEvent, path);
                return null;
            }

            var certificate = IsPkcs12(path)
                ? X509CertificateLoader.LoadPkcs12FromFile(
                    path, password, X509KeyStorageFlags.EphemeralKeySet)
                : LoadPem(path, password);

            if (certificate is null || !certificate.HasPrivateKey)
            {
                certificate?.Dispose();
                LogOnce(logger, InvalidEvent, path);
                return null;
            }

            return certificate;
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or CryptographicException
            or ArgumentException
            or NotSupportedException)
        {
            // Parola/anahtar değil, yalnız yol ve istisna loglanır.
            LogOnce(logger, InvalidEvent, path, exception);
            return null;
        }
    }

    /// <summary>
    /// Booking Program'ı kapsam dışı olduğu için Availability kanalı yapılandırmayı doğrudan
    /// ortamdan okur: container'da <c>Mtls__ClientCertPath</c>/<c>Mtls__ClientCertPassword</c>
    /// .NET yapılandırmasındaki <c>Mtls:ClientCertPath</c> ile aynı değerlerdir. Anahtar hiç
    /// verilmemişse (laptop dev, test host'ları) <c>null</c> döner ve <b>log üretmez</b>: mTLS
    /// istemci tarafı yapılandırılmamış demektir, "eksik dosya" değildir.
    /// </summary>
    public static X509Certificate2? LoadFromEnvironment(ILogger? logger = null)
    {
        var path = ReadEnvironment(PathEnvironmentVariable, "Mtls:ClientCertPath");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var password = ReadEnvironment(PasswordEnvironmentVariable, "Mtls:ClientCertPassword");
        return Load(path, password, logger);
    }

    private static string? ReadEnvironment(string primary, string fallback)
        => Environment.GetEnvironmentVariable(primary)
            ?? Environment.GetEnvironmentVariable(fallback);

    private static bool IsPkcs12(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".pfx", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".p12", StringComparison.OrdinalIgnoreCase);
    }

    private static X509Certificate2? LoadPem(string path, string? password)
    {
        // PEM seti: leaf sertifika + aynı adlı `.key`; anahtar yoksa istemci kimliği kurulamaz.
        // Anahtar tek dosyada (cert + key) verilmişse `CreateFromPemFile(path)` onu okur; hiç
        // anahtar yoksa CryptographicException fırlar ve `Load` bunu "invalid" olarak loglar.
        var keyPath = Path.ChangeExtension(path, ".key");

        if (!File.Exists(keyPath))
        {
            return X509Certificate2.CreateFromPemFile(path);
        }

        // Parola yalnız şifreli PEM anahtarı içindir; PFX dışındaki setlerde parola verilse bile
        // açık anahtar önce denenir (dev PEM seti parolasız üretilir).
        try
        {
            return X509Certificate2.CreateFromPemFile(path, keyPath);
        }
        catch (CryptographicException) when (!string.IsNullOrEmpty(password))
        {
            return X509Certificate2.CreateFromEncryptedPemFile(path, password, keyPath);
        }
    }

    private static void LogOnce(
        ILogger? logger,
        string eventName,
        string? path,
        Exception? exception = null)
    {
        if (logger is null || !LoggedEvents.TryAdd(eventName, 0))
        {
            return;
        }

        if (exception is null)
        {
            logger.LogWarning("{MtlsEvent}: client certificate {ClientCertPath}", eventName, path);
        }
        else
        {
            logger.LogWarning(
                exception, "{MtlsEvent}: client certificate {ClientCertPath}", eventName, path);
        }
    }
}
