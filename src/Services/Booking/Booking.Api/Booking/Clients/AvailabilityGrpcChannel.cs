using System.Security.Cryptography.X509Certificates;
using Booking.Api.Auth.Client;
using Booking.Api.Transport;
using Grpc.Core;
using Grpc.Net.Client;
using Kirala.Auth;
using Microsoft.Extensions.Logging;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// P6-C2 (D-P6C-14) / P8-A (D-P8-3 rev 2): Booking → Availability gRPC kanalı. Kanal singleton'dır;
/// her çağrıda <c>authorization: Bearer &lt;servis token&gt;</c> metadata'sı <see cref="CallCredentials"/>
/// ile eklenir. Token cache'i <see cref="IServiceTokenProvider"/> içindedir; yenileme çağrı başına görünür.
/// <para>
/// P8-A: taşıma TLS'tir. <c>GrpcChannel</c>, <c>SslCredentials(ca)</c>'yı desteklemediği için
/// (ölçüm: <c>SslCredentials with non-null arguments is not supported by GrpcChannel</c>) özel CA
/// güveni <see cref="SocketsHttpHandler.SslOptions"/> üzerindeki doğrulama callback'inde kurulur:
/// zincir yalnız dev CA'ya (<see cref="X509ChainTrustMode.CustomRootTrust"/>) dayanır, sistem köklerine
/// güvenilmez ve name-mismatch reddedilir. <c>SslCredentials()</c> yalnız güvenli kanalı ve
/// <see cref="CallCredentials"/> taşıyıcısını kurar; güvensiz kanal bayrağı üretim yolunda kullanılmaz.
/// </para>
/// <para>
/// P13 (D-P13-3/5): istemci sertifikası <c>Mtls__ClientCertPath</c>/<c>Mtls__ClientCertPassword</c>
/// (compose'da <c>Mtls:ClientCertPath</c>) verildiğinde aynı handler'ın
/// <see cref="SocketsHttpHandler.SslOptions"/>'una eklenir. Sertifika yüklenemezse kanal yine kurulur;
/// istemci sertifikasız el sıkışma Availability'de reddedilir ve çağrı mevcut
/// <c>availability.unavailable</c> eşlemesine düşer. Insecure fallback yoktur.
/// </para>
/// <para>
/// Testler gerçek TLS taşımayan in-process TestServer'a bağlandığı için ayrı ve açıkça işaretli
/// <see cref="CreateInsecureForTests"/> yolunu kullanır (AC-15/AC-33 gövdeleri değişmez).
/// </para>
/// </summary>
public static class AvailabilityGrpcChannel
{
    /// <summary>D-P6C-15: <c>Auth:ServiceClients:Availability</c> istemcisinin adı.</summary>
    public const string ClientName = "Availability";

    private const string CaMissingEvent = "availability.tls.ca_missing";
    private const string CaInvalidEvent = "availability.tls.ca_invalid";

    /// <summary>
    /// Verilen adrese TLS'li ve token'lı kanal kurar. <paramref name="caPath"/> yalnız dev CA'yı
    /// içeren PEM dosyasıdır; dosya yok/bozuksa <b>burada hata verilmez</b> (D-P8-4): doğrulama
    /// callback'i her el sıkışmayı reddeder, ilk çağrı mevcut <c>availability.unavailable</c>
    /// eşlemesine düşer ve <c>availability.tls.ca_missing</c> bir kez loglanır.
    /// </summary>
    public static GrpcChannel Create(
        string address,
        IServiceTokenProvider tokenProvider,
        string caPath,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(caPath);

        var roots = CustomCaTrust.LoadRootCa(caPath, CaMissingEvent, CaInvalidEvent, logger);

        var handler = new SocketsHttpHandler();

        // P13: istemci sertifikası yalnız yapılandırıldıysa yüklenir (laptop dev/test'te anahtar
        // yoktur; bu yol hiç çalışmaz). Yüklenemezse null kalır: insecure yok.
        var clientCertificate = MtlsClientCertificate.LoadFromEnvironment(logger);
        if (clientCertificate is not null)
        {
            handler.SslOptions.ClientCertificates = new X509CertificateCollection
            {
                clientCertificate,
            };
        }

        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
            roots is not null && CustomCaTrust.ValidateCertificate(roots, certificate, errors);

        return GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            Credentials = ChannelCredentials.Create(new SslCredentials(), CreateCallCredentials(tokenProvider)),
            // Handler bu metotta oluşturuldu; kanal kapanınca sahipliğiyle birlikte kapansın.
            HttpHandler = handler,
            DisposeHttpClient = true,
        });
    }

    /// <summary>
    /// <b>Yalnız in-process TestServer içindir</b> (AC-15/AC-33): gerçek TLS yoktur; TestServer
    /// handler'ı verilir ve <c>CallCredentials</c> güvensiz kanalda taşınır. Üretim yolu
    /// <see cref="Create"/>'tir ve bu bayrağı kullanmaz.
    /// </summary>
    internal static GrpcChannel CreateInsecureForTests(
        string address,
        IServiceTokenProvider tokenProvider,
        HttpMessageHandler handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        ArgumentNullException.ThrowIfNull(handler);

        return GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            Credentials = ChannelCredentials.Create(
                ChannelCredentials.Insecure,
                CreateCallCredentials(tokenProvider)),
            // Yalnız test: in-process TestServer'da TLS el sıkışması yok; üretimde kullanılmaz.
            UnsafeUseInsecureChannelCallCredentials = true,
            HttpHandler = handler,
        });
    }

    private static CallCredentials CreateCallCredentials(IServiceTokenProvider tokenProvider)
        => CallCredentials.FromInterceptor(async (context, metadata) =>
        {
            var token = await tokenProvider
                .GetTokenAsync(ClientName, context.CancellationToken)
                .ConfigureAwait(false);

            metadata.Add("authorization", "Bearer " + token);
        });
}
