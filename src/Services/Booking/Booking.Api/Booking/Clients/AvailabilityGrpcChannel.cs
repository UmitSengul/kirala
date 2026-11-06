using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Booking.Api.Auth.Client;
using Grpc.Core;
using Grpc.Net.Client;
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

    // D-P8-4: CA sorunu yalnız bir kez loglanır (kanal singleton; çağrı başına gürültü yok).
    private static int _caProblemLogged;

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

        var roots = LoadRootCa(caPath, logger);

        var handler = new SocketsHttpHandler();
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
            roots is not null && ValidateCertificate(roots, certificate, errors);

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

    /// <summary>D-P8-3 rev 2: sistem zinciri hataları beklenen; zincir yalnız verilen CA ile kurulur.</summary>
    private static bool ValidateCertificate(
        X509Certificate2Collection roots,
        X509Certificate? certificate,
        SslPolicyErrors errors)
    {
        // Name-mismatch veya sertifika yokluğu kesin ret. ChainErrors beklenen (özel CA sistemde yok).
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

    private static X509Certificate2Collection? LoadRootCa(string caPath, ILogger? logger)
    {
        try
        {
            if (!File.Exists(caPath))
            {
                LogCaProblem(logger, CaMissingEvent, caPath);
                return null;
            }

            var pem = File.ReadAllText(caPath);
            if (string.IsNullOrWhiteSpace(pem))
            {
                LogCaProblem(logger, CaInvalidEvent, caPath);
                return null;
            }

            var roots = new X509Certificate2Collection();
            roots.ImportFromPem(pem);

            if (roots.Count == 0)
            {
                LogCaProblem(logger, CaInvalidEvent, caPath);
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
            LogCaProblem(logger, CaInvalidEvent, caPath, exception);
            return null;
        }
    }

    private static void LogCaProblem(ILogger? logger, string eventName, string caPath, Exception? exception = null)
    {
        if (logger is null || Interlocked.Exchange(ref _caProblemLogged, 1) != 0)
        {
            return;
        }

        if (exception is null)
        {
            logger.LogWarning("{AvailabilityTlsEvent}: CA {CaPath}", eventName, caPath);
        }
        else
        {
            logger.LogWarning(exception, "{AvailabilityTlsEvent}: CA {CaPath}", eventName, caPath);
        }
    }
}
