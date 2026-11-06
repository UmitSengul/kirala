using Grpc.Core;
using Grpc.Net.Client;

namespace Availability.Tests.Infrastructure;

/// <summary>
/// P6-C2 (D-P6C-16): Availability gRPC test kanalı. <paramref name="token"/> verilirse her çağrıya
/// <c>authorization: Bearer &lt;token&gt;</c> metadata'sı <see cref="CallCredentials"/> ile eklenir;
/// <c>null</c> anonim kanaldır (AC-29).
/// <para>
/// TestServer handler'ı verildiği için çağrılar in-process gerçek gRPC hattından geçer; sahte
/// yanıt üretilmez.
/// </para>
/// </summary>
public static class ServiceTokenChannel
{
    public static GrpcChannel Create(AvailabilityApiFactory factory, string? token)
    {
        ArgumentNullException.ThrowIfNull(factory);

        var options = new GrpcChannelOptions
        {
            HttpHandler = factory.Server.CreateHandler(),
        };

        if (!string.IsNullOrWhiteSpace(token))
        {
            options.Credentials = ChannelCredentials.Create(
                ChannelCredentials.Insecure,
                CallCredentials.FromInterceptor((_, metadata) =>
                {
                    metadata.Add("authorization", "Bearer " + token);

                    return Task.CompletedTask;
                }));

            // D-P6C-13: gRPC h2c (TLS'siz) iç ağ; h2c zorunluluğu, P8 TLS/mTLS ile kaldırılacak
            // (borç #39). Grpc.Net.Client bu bayrak olmadan güvensiz kanalda CallCredentials'ı
            // reddeder (kanal kurulurken InvalidOperationException).
            options.UnsafeUseInsecureChannelCallCredentials = true;
        }

        return GrpcChannel.ForAddress(factory.Server.BaseAddress, options);
    }
}
