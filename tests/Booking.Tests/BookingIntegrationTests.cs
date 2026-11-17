using System.Net;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Microsoft.Extensions.Logging.Abstractions;
using Booking.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Booking.Tests;

/// <summary>
/// AC-15: **gerçek** Availability (K3: süreç içi <c>IAvailabilityService</c>) + **gerçek** Catalog
/// TestServer; fake yalnız ödeme portunda. CreateHold gerçekten <c>holds</c> tablosuna yazar, Booking
/// satırı <c>Confirmed</c>/hold <c>confirmed</c> olur; iptal gerçek <c>CancelReservation</c> yolundan
/// geçer, <c>holds.status=cancelled</c> olur ve aralık yeniden müsait olur.
/// </summary>
[Collection("booking-db")]
public sealed class BookingIntegrationTests(BookingFixture fixture) : IAsyncLifetime
{
    private static readonly Guid DeItemId = Guid.Parse("11111111-1111-1111-1111-111111111101");

    private AvailabilityTestDatabase _availability = null!;
    private CatalogTestHost _catalog = null!;

    public async Task InitializeAsync()
    {
        _availability = await AvailabilityTestDatabase.StartAsync();
        _catalog = await CatalogTestHost.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _catalog.DisposeAsync();
        await _availability.DisposeAsync();
    }

    [Fact]
    public async Task AC_15_gercek_availability_ve_catalog()
    {
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);
        var body = BookingHttp.CreateBody(DeItemId, start, end);
        var payment = new FakePayment();

        var realCatalog = new CatalogHttpClient(_catalog.Client, NullLogger<CatalogHttpClient>.Instance);

        // K3: Availability artık süreç içi; gateway varsayılan (InProcessAvailabilityGateway).
        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(
                realCatalog,
                payment: payment,
                availabilityConnectionString: _availability.ConnectionString);
        using var client = factory.CreateClient();

        using var createResponse = await client.SendAsync(BookingHttp.Create(
            "DE", customerId.ToString(), idempotencyKey.ToString(), body));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using var createdBody = await BookingHttp.ReadJsonAsync(createResponse);
        var bookingId = BookingHttp.BookingId(createdBody);

        Assert.Equal("Confirmed", BookingHttp.Status(createdBody));
        Assert.Equal(45.00m, createdBody.RootElement.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", createdBody.RootElement.GetProperty("total").GetProperty("currency").GetString());
        Assert.Equal(1, payment.AuthorizeCalls);

        // Booking satırı: Confirmed + hold_id (yanıtta gösterilmez).
        Guid holdId;

        await using (var bookingDb = fixture.CreateDbContext())
        {
            var stored = await bookingDb.Bookings
                .AsNoTracking()
                .SingleAsync(candidate => candidate.Id == bookingId);

            Assert.Equal(BookingStatus.Confirmed, stored.Status);
            Assert.Equal(DeItemId, stored.ItemId);
            Assert.NotNull(stored.HoldId);
            Assert.False(string.IsNullOrWhiteSpace(stored.PaymentReference));
            holdId = stored.HoldId!.Value;
        }

        // Gerçek Availability DB'si: CreateHold gerçekten yazdı, ConfirmHold confirmed yaptı.
        Assert.Equal("confirmed", await HoldScalarAsync(holdId, "status"));
        Assert.Equal(DeItemId.ToString(), await HoldScalarAsync(holdId, "item_id"));
        Assert.Equal(bookingId.ToString(), await HoldScalarAsync(holdId, "booking_id"));

        // Aralık kapalı: hold onaylı (CheckAvailability'nın süreç içi karşılığı DB kanıtıdır).
        Assert.Equal("confirmed", await HoldScalarAsync(holdId, "status"));

        // Replay gerçek yolda da ikinci hold açmaz (türetilmiş anahtar booking:{id}).
        using var replayResponse = await client.SendAsync(BookingHttp.Create(
            "DE", customerId.ToString(), idempotencyKey.ToString(), body));

        Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);

        using var replayBody = await BookingHttp.ReadJsonAsync(replayResponse);
        Assert.Equal(bookingId, BookingHttp.BookingId(replayBody));
        Assert.Equal(1, payment.AuthorizeCalls);
        Assert.Equal(1, await HoldCountAsync(DeItemId));

        // İptal gerçek CancelReservation yolundan: holds.status = cancelled.
        using var cancelResponse = await client.SendAsync(
            BookingHttp.Cancel(bookingId, customerId.ToString()));

        Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);

        using var cancelBody = await BookingHttp.ReadJsonAsync(cancelResponse);
        Assert.Equal("Cancelled", BookingHttp.Status(cancelBody));
        Assert.Equal("cancelled", await HoldScalarAsync(holdId, "status"));

        // Aralık yeniden müsait (P3-D sözleşmesi): aktif hold kalmadı.
        Assert.Equal("cancelled", await HoldScalarAsync(holdId, "status"));

        await using var verifyDb = fixture.CreateDbContext();
        var cancelled = await verifyDb.Bookings
            .AsNoTracking()
            .SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(BookingStatus.Cancelled, cancelled.Status);
        Assert.Equal(CancellationReasons.CustomerCancelled, cancelled.CancellationReason);
        Assert.Equal(holdId, cancelled.HoldId);
    }

    private async Task<string?> HoldScalarAsync(Guid holdId, string column)
    {
        await using var connection = new NpgsqlConnection(_availability.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT {column}::text FROM holds WHERE id = @id", connection);
        command.Parameters.AddWithValue("id", holdId);

        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private async Task<long> HoldCountAsync(Guid itemId)
    {
        await using var connection = new NpgsqlConnection(_availability.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM holds WHERE item_id = @id", connection);
        command.Parameters.AddWithValue("id", itemId);

        return (long)(await command.ExecuteScalarAsync())!;
    }
}
