using Booking.Api.Booking.Clients;
using Kirala.Contracts.Payment;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booking.Tests.Infrastructure;

/// <summary>K4: <see cref="InProcessPaymentGateway"/>'i verilen <see cref="FakePaymentService"/> ile kurar.</summary>
public static class InProcessPaymentGatewayFactory
{
    public static InProcessPaymentGateway Create(
        FakePaymentService service,
        TimeSpan? timeout = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPaymentService>(service);

        var provider = services.BuildServiceProvider();

        return new InProcessPaymentGateway(
            provider.GetRequiredService<IServiceScopeFactory>(),
            timeout ?? TimeSpan.FromMilliseconds(200),
            NullLogger<InProcessPaymentGateway>.Instance);
    }
}
