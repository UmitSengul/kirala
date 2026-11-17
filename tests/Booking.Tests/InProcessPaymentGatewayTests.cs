using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Ports;
using Booking.Tests.Infrastructure;
using Kirala.Contracts.Payment;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Booking.Tests;

/// <summary>
/// K4: <see cref="InProcessPaymentGateway"/>'in sonuç eşlemesi ve 5 sn (testte kısa) bütçesi,
/// kaldırılan HTTP istemcisiyle birebir olmalı (Booking port'ları değişmez).
/// </summary>
public sealed class InProcessPaymentGatewayTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(200);

    [Fact]
    public async Task K4_authorize_basarili_payment_referansi_doner()
    {
        var paymentId = Guid.NewGuid();
        var gateway = CreateGateway(service =>
            service.Authorize = _ => Task.FromResult<PaymentAuthorizationResult>(
                new PaymentAuthorizationResult.Authorized(paymentId)));

        var outcome = await gateway.AuthorizeAsync(
            Guid.NewGuid(), Guid.NewGuid(), new Money(45.00m, "EUR"), "idem-1");

        var authorized = Assert.IsType<PaymentOutcome.Authorized>(outcome);
        Assert.Equal(paymentId.ToString(), authorized.Reference);
    }

    [Fact]
    public async Task K4_authorize_reddi_declined_doner()
    {
        var gateway = CreateGateway(service =>
            service.Authorize = _ => Task.FromResult<PaymentAuthorizationResult>(
                new PaymentAuthorizationResult.Declined("payment.declined")));

        var outcome = await gateway.AuthorizeAsync(
            Guid.NewGuid(), Guid.NewGuid(), new Money(45.00m, "EUR"), "idem-1");

        var declined = Assert.IsType<PaymentOutcome.Declined>(outcome);
        Assert.Equal("payment.declined", declined.Code);
    }

    [Fact]
    public async Task K4_capture_gecersiz_gecis_invalid_transition_doner()
    {
        var gateway = CreateGateway(service =>
            service.Capture = _ => Task.FromResult<PaymentCaptureResult>(
                new PaymentCaptureResult.InvalidTransition()));

        var outcome = await gateway.CaptureAsync(Guid.NewGuid().ToString(), "idem-2");

        Assert.IsType<CaptureOutcome.InvalidTransition>(outcome);
    }

    [Fact]
    public async Task K4_zaten_iade_edilmis_refund_already_refunded_doner()
    {
        var gateway = CreateGateway(service =>
            service.Refund = _ => Task.FromResult<PaymentRefundResult>(
                new PaymentRefundResult.AlreadyRefunded()));

        var outcome = await gateway.RefundAsync(Guid.NewGuid().ToString(), "idem-3");

        Assert.IsType<RefundOutcome.AlreadyRefunded>(outcome);
    }

    [Fact]
    public async Task K4_bilinmeyen_payment_void_not_found_doner()
    {
        var gateway = CreateGateway(service =>
            service.Void = _ => Task.FromResult<PaymentVoidResult>(new PaymentVoidResult.NotFound()));

        var outcome = await gateway.VoidAsync(Guid.NewGuid().ToString());

        Assert.IsType<VoidOutcome.NotFound>(outcome);
    }

    [Fact]
    public async Task K4_zaman_asimi_ve_istisna_unavailable_a_duser()
    {
        // Payments:TimeoutSeconds aşımı (eski HTTP timeout eşlemesi).
        var slow = CreateGateway(service =>
            service.Authorize = async token =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token);
                return new PaymentAuthorizationResult.Authorized(Guid.NewGuid());
            });

        var timedOut = await slow.AuthorizeAsync(
            Guid.NewGuid(), Guid.NewGuid(), new Money(45.00m, "EUR"), "idem-4");

        Assert.IsType<PaymentOutcome.Unavailable>(timedOut);

        // Beklenmeyen istisna da Unavailable (eski ağ hatası eşlemesi).
        var failing = CreateGateway(service =>
            service.Void = _ => throw new InvalidOperationException("payment db erişilemez"));

        var failed = await failing.VoidAsync(Guid.NewGuid().ToString());

        Assert.IsType<VoidOutcome.Unavailable>(failed);
    }

    private static InProcessPaymentGateway CreateGateway(Action<FakePaymentService> configure)
    {
        var service = new FakePaymentService();
        configure(service);

        var services = new ServiceCollection();
        services.AddSingleton<IPaymentService>(service);

        var provider = services.BuildServiceProvider();

        return new InProcessPaymentGateway(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Timeout,
            NullLogger<InProcessPaymentGateway>.Instance);
    }
}
