namespace Booking.Tests.Infrastructure;

/// <summary>
/// P5-B gerçek entegrasyon host'ları: Payment + Availability + Catalog (her biri kendi geçici
/// DB'siyle). Sınıf başına bir kez başlatılır; testler Booking DB'sini <see cref="BookingFixture"/>'dan alır.
/// </summary>
public sealed class PaymentIntegrationHosts : IAsyncLifetime
{
    /// <summary>Catalog migration'ının tohumladığı DE ürünleri (testler çakışmasın diye ayrı item).</summary>
    public static readonly Guid DeItemId = Guid.Parse("11111111-1111-1111-1111-111111111101");

    public static readonly Guid DeItemId2 = Guid.Parse("11111111-1111-1111-1111-111111111102");

    public static readonly Guid DeItemId3 = Guid.Parse("11111111-1111-1111-1111-111111111103");

    public static readonly Guid DeItemId4 = Guid.Parse("11111111-1111-1111-1111-111111111104");

    public PaymentTestHost Payment { get; private set; } = null!;

    public AvailabilityTestHost Availability { get; private set; } = null!;

    public CatalogTestHost Catalog { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Payment = await PaymentTestHost.StartAsync();
        Availability = await AvailabilityTestHost.StartAsync();
        Catalog = await CatalogTestHost.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await Catalog.DisposeAsync();
        await Availability.DisposeAsync();
        await Payment.DisposeAsync();
    }
}
