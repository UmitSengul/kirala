using Kirala.Messaging.Consumer;

namespace Settlement.Api.Events;

/// <summary>
/// Paylaşılan <see cref="RabbitMqConsumerHost"/> singleton'dır; DbContext ise scoped olmalıdır.
/// Bu sarmalayıcı her mesaj için yeni bir DI scope açar (P20-B).
/// </summary>
public sealed class ScopedSettlementConsumer(IServiceScopeFactory scopeFactory) : IConsumerHandler
{
    public async Task<ConsumerHandlingResult> HandleAsync(
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<SettlementEventDispatcher>();

        return await dispatcher.HandleAsync(body, cancellationToken);
    }
}
