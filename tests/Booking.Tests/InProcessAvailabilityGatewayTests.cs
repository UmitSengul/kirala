using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Ports;
using Booking.Tests.Infrastructure;
using Kirala.Contracts.Availability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booking.Tests;

/// <summary>
/// K3: <see cref="InProcessAvailabilityGateway"/>'in hata eşlemesi, kaldırılan gRPC gateway'iyle
/// birebir aynı olmalı (Booking port'ları değişmez).
/// </summary>
public sealed class InProcessAvailabilityGatewayTests
{
    [Fact]
    public async Task K3_already_exists_hold_outcome_already_exists()
    {
        var gateway = CreateGateway(service =>
            service.CreateHold = () => Task.FromResult<HoldCreationResult>(new HoldCreationResult.AlreadyExists()));

        var outcome = await gateway.CreateHoldAsync(
            Guid.NewGuid(), Start(), Start().AddHours(1), Guid.NewGuid(), NewKey());

        Assert.IsType<HoldOutcome.AlreadyExists>(outcome);
    }

    [Fact]
    public async Task K3_invalid_period_hold_outcome_invalid_period()
    {
        var gateway = CreateGateway(service =>
            service.CreateHold = () => Task.FromResult<HoldCreationResult>(new HoldCreationResult.InvalidPeriod()));

        var outcome = await gateway.CreateHoldAsync(
            Guid.NewGuid(), Start(), Start().AddHours(1), Guid.NewGuid(), NewKey());

        Assert.IsType<HoldOutcome.InvalidPeriod>(outcome);
    }

    [Fact]
    public async Task K3_item_not_found_hold_outcome_unavailable()
    {
        var gateway = CreateGateway(service =>
            service.CreateHold = () => Task.FromResult<HoldCreationResult>(new HoldCreationResult.Unavailable()));

        var outcome = await gateway.CreateHoldAsync(
            Guid.NewGuid(), Start(), Start().AddHours(1), Guid.NewGuid(), NewKey());

        Assert.IsType<HoldOutcome.Unavailable>(outcome);
    }

    [Fact]
    public async Task K3_beklenmeyen_istisna_unavailable_a_duser()
    {
        var gateway = CreateGateway(service =>
            service.ConfirmHold = () => throw new InvalidOperationException("availability db erişilemez"));

        var outcome = await gateway.ConfirmHoldAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.IsType<ConfirmOutcome.Unavailable>(outcome);
    }

    private static InProcessAvailabilityGateway CreateGateway(Action<FakeAvailabilityService> configure)
    {
        var service = new FakeAvailabilityService();
        configure(service);

        var services = new ServiceCollection();
        services.AddSingleton<IAvailabilityService>(service);

        var provider = services.BuildServiceProvider();

        return new InProcessAvailabilityGateway(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<InProcessAvailabilityGateway>.Instance);
    }

    private static DateTimeOffset Start() => TimeProvider.System.GetUtcNow().AddDays(2);

    private static string NewKey() => Guid.NewGuid().ToString("N");
}
