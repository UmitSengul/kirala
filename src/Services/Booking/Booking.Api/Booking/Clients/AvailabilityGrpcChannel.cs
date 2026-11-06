using Booking.Api.Auth.Client;
using Grpc.Core;
using Grpc.Net.Client;

namespace Booking.Api.Booking.Clients;

/// <summary>
/// P6-C2 (D-P6C-14): Booking → Availability gRPC kanalı. Kanal singleton'dır; her çağrıda
/// <c>authorization: Bearer &lt;servis token&gt;</c> metadata'sı <see cref="CallCredentials"/> ile eklenir.
/// Token cache'i <see cref="IServiceTokenProvider"/> içindedir; yenileme çağrı başına görünür.
/// <para>
/// Kanal kurulumu tek yerde tutulur: <c>Program.cs</c> üretim kanalını, testler ise TestServer
/// handler'ı vererek <b>aynı</b> yolu kullanır (AC-15/AC-33).
/// </para>
/// </summary>
public static class AvailabilityGrpcChannel
{
    /// <summary>D-P6C-15: <c>Auth:ServiceClients:Availability</c> istemcisinin adı.</summary>
    public const string ClientName = "Availability";

    /// <summary>
    /// Verilen adrese token'lı kanal kurar. <paramref name="httpHandler"/> yalnız testte
    /// (in-process TestServer) verilir; üretimde <c>null</c>'dır.
    /// </summary>
    public static GrpcChannel Create(
        string address,
        IServiceTokenProvider tokenProvider,
        HttpMessageHandler? httpHandler = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentNullException.ThrowIfNull(tokenProvider);

        var credentials = ChannelCredentials.Create(
            ChannelCredentials.Insecure,
            CallCredentials.FromInterceptor(async (context, metadata) =>
            {
                var token = await tokenProvider
                    .GetTokenAsync(ClientName, context.CancellationToken)
                    .ConfigureAwait(false);

                metadata.Add("authorization", "Bearer " + token);
            }));

        return GrpcChannel.ForAddress(address, new GrpcChannelOptions
        {
            Credentials = credentials,
            HttpHandler = httpHandler,
        });
    }
}
