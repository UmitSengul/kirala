using Grpc.Core;
using Grpc.Core.Interceptors;

namespace Availability.Api.Grpc;

/// <summary>
/// AC-10: her gRPC çağrısı deadline taşımalı. Deadline'sız çağrı işe girmeden reddedilir.
/// </summary>
public sealed class DeadlineInterceptor : Interceptor
{
    public override Task<TResponse> UnaryServerHandler<TRequest, TResponse>(
        TRequest request,
        ServerCallContext context,
        UnaryServerMethod<TRequest, TResponse> continuation)
    {
        EnsureDeadline(context);
        return continuation(request, context);
    }

    public override Task ServerStreamingServerHandler<TRequest, TResponse>(
        TRequest request,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        EnsureDeadline(context);
        return continuation(request, responseStream, context);
    }

    public override Task<TResponse> ClientStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        ServerCallContext context,
        ClientStreamingServerMethod<TRequest, TResponse> continuation)
    {
        EnsureDeadline(context);
        return continuation(requestStream, context);
    }

    public override Task DuplexStreamingServerHandler<TRequest, TResponse>(
        IAsyncStreamReader<TRequest> requestStream,
        IServerStreamWriter<TResponse> responseStream,
        ServerCallContext context,
        DuplexStreamingServerMethod<TRequest, TResponse> continuation)
    {
        EnsureDeadline(context);
        return continuation(requestStream, responseStream, context);
    }

    private static void EnsureDeadline(ServerCallContext context)
    {
        // Grpc.Core, deadline verilmediğinde DateTime.MaxValue raporlar.
        if (context.Deadline == DateTime.MaxValue)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "deadline required"));
        }
    }
}
