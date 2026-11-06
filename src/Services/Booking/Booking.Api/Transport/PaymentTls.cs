using System.Security.Cryptography.X509Certificates;
using Kirala.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Transport;

/// <summary>
/// P8-B (D-P8B-3/4): Booking → Payment HTTP hattının TLS yapılandırması. Primary handler özel CA
/// güveniyle kurulur; CA yolu <c>Payment:CaPath</c> (varsayılan <see cref="DefaultCaPath"/>).
/// <para>
/// CA yok/boş/bozukken handler <b>oluşturulabilir</b>: doğrulama callback'i her el sıkışmayı
/// reddeder, ilk çağrı mevcut <c>payment.unavailable</c> (503) eşlemesine düşer; startup çökmez.
/// Olaylar (<c>payment.tls.ca_missing</c>/<c>ca_invalid</c>/<c>handshake_failed</c>) bir kez loglanır.
/// Sistem köklerine güven ve insecure'e düşüş yoktur.
/// </para>
/// <para>
/// P13 (D-P13-3/5): <c>Mtls:ClientCertPath</c>/<c>Mtls:ClientCertPassword</c> verildiğinde aynı
/// handler istemci sertifikasını (<c>booking-client</c>) sunar. Sertifika yüklenemezse handler yine
/// kurulur ama sertifikasız el sıkışma Payment'ta reddedilir; çağrı mevcut <c>payment.unavailable</c>
/// eşlemesine düşer. Insecure fallback yoktur.
/// </para>
/// </summary>
public static class PaymentTls
{
    /// <summary>Compose'da CA <c>/certs/ca.crt</c>'ye mount edilir (P8-A ile aynı dev CA).</summary>
    public const string DefaultCaPath = "/certs/ca.crt";

    public const string CaMissingEvent = "payment.tls.ca_missing";
    public const string CaInvalidEvent = "payment.tls.ca_invalid";
    public const string HandshakeFailedEvent = "payment.tls.handshake_failed";

    /// <summary>
    /// Payment HttpClient'ının primary handler'ı. <c>Payment:CaPath</c> hiç yoksa
    /// <see cref="DefaultCaPath"/> kullanılır; açıkça boş bırakılmışsa "CA yok" sayılır (503).
    /// </summary>
    public static SocketsHttpHandler CreateHandler(IConfiguration configuration, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);

        // Anahtar hiç yoksa varsayılan; açıkça boş bırakılmışsa boş yol "CA yok" sayılır (503).
        var caPath = configuration["Payment:CaPath"] ?? DefaultCaPath;

        var roots = CustomCaTrust.LoadRootCa(caPath, CaMissingEvent, CaInvalidEvent, logger);

        var handler = new SocketsHttpHandler();

        // P13: istemci sertifikası yalnız açıkça yapılandırıldıysa yüklenir (laptop dev/test'te
        // anahtar yoktur ve bu yol hiç çalışmaz). Yüklenemezse null kalır: insecure yok.
        var clientCertPath = configuration["Mtls:ClientCertPath"];
        if (!string.IsNullOrWhiteSpace(clientCertPath))
        {
            var clientCertificate = MtlsClientCertificate.Load(
                clientCertPath,
                configuration["Mtls:ClientCertPassword"],
                logger);

            if (clientCertificate is not null)
            {
                handler.SslOptions.ClientCertificates = new X509CertificateCollection
                {
                    clientCertificate,
                };
            }
        }

        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
        {
            if (roots is null)
            {
                return false;
            }

            if (CustomCaTrust.ValidateCertificate(roots, certificate, errors))
            {
                return true;
            }

            CustomCaTrust.LogOnce(logger, HandshakeFailedEvent, caPath, errors);
            return false;
        };

        return handler;
    }
}
