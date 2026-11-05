namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-14: yalnız belirtilen yol sonuna (ör. <c>/capture</c>) <c>X-Payment-Simulation</c> başlığı
/// ekler. Booking'in üretim istemcisi bu başlığı hiç göndermez; kanca yalnız test hattındadır.
/// </summary>
public sealed class PaymentSimulationHandler(string simulation, string pathSuffix) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } uri
            && uri.AbsolutePath.EndsWith(pathSuffix, StringComparison.OrdinalIgnoreCase))
        {
            request.Headers.TryAddWithoutValidation("X-Payment-Simulation", simulation);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
