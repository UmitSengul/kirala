using Kirala.Messaging.Consumer;
using Microsoft.Extensions.Options;
using Search.Api.Configuration;

namespace Search.Api.Admin;

/// <summary>D-P4-6: DLQ replay ucu; yalnız Development.</summary>
public static class AdminEndpoints
{
    public const string ReplayDlqPath = "/api/search/admin/replay-dlq";
    public const string NotAllowedCode = "admin.not_allowed";

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost(ReplayDlqPath, ReplayDlq);
        return app;
    }

    private static async Task<IResult> ReplayDlq(
        IWebHostEnvironment environment,
        RabbitMqDlqReplayer replayer,
        IOptions<SearchOptions> options,
        CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: NotAllowedCode,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = NotAllowedCode,
                });
        }

        var replayed = await replayer.ReplayAllAsync(
            options.Value.DeadLetterQueueName,
            options.Value.QueueName,
            cancellationToken);

        return Results.Ok(new ReplayDlqResponse(replayed));
    }

    public sealed record ReplayDlqResponse(int Replayed);
}
