using System.Net;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Booking.Tests;

/// <summary>
/// K3: Booking → Availability süreç içi. Bu testler telafi/iptal/idempotency davranışını **gerçek**
/// Availability şemasıyla doğrular (eski gRPC entegrasyon testlerinin süreç içi karşılığı).
/// </summary>
[Collection("booking-db")]
public sealed class BookingInProcessAvailabilityTests(BookingFixture fixture, CatalogAvailabilityHosts hosts)
    : IClassFixture<CatalogAvailabilityHosts>
{
    [Fact]
    public async Task K3_odeme_reddi_hold_u_birakir()
    {
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);
        var itemId = Guid.Parse("11111111-1111-1111-1111-111111111102");
        var payment = new FakePayment(decline: true);

        using var factory = CreateFactory(payment);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(
            BookingHttp.Create("DE", customerId.ToString(), idempotencyKey.ToString(),
                BookingHttp.CreateBody(itemId, start, end)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        using var problem = await BookingHttp.ReadJsonAsync(response);
        Assert.Equal(BookingErrors.PaymentDeclined, BookingHttp.Code(problem));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking()
            .SingleAsync(candidate => candidate.CustomerId == customerId);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PaymentDeclined, stored.CancellationReason);
        Assert.NotNull(stored.HoldId);

        // Hold açık kalmaz: authorize reddedilince ReleaseHold ile bırakılır.
        Assert.Equal("released", await HoldScalarAsync(stored.HoldId!.Value, "status"));
    }

    [Fact]
    public async Task K3_ayni_idempotency_anahtari_tek_hold_uretir()
    {
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);
        var itemId = Guid.Parse("11111111-1111-1111-1111-111111111103");
        var payment = new FakePayment();

        using var factory = CreateFactory(payment);
        using var client = factory.CreateClient();

        using var first = await client.SendAsync(
            BookingHttp.Create("DE", customerId.ToString(), idempotencyKey.ToString(),
                BookingHttp.CreateBody(itemId, start, end)));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var firstBody = await BookingHttp.ReadJsonAsync(first);
        var bookingId = BookingHttp.BookingId(firstBody);

        // Aynı anahtar + aynı gövde: replay (tek hold, tek authorize).
        using var replay = await client.SendAsync(
            BookingHttp.Create("DE", customerId.ToString(), idempotencyKey.ToString(),
                BookingHttp.CreateBody(itemId, start, end)));

        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        using var replayBody = await BookingHttp.ReadJsonAsync(replay);
        Assert.Equal(bookingId, BookingHttp.BookingId(replayBody));
        Assert.Equal(1, payment.AuthorizeCalls);
        Assert.Equal(1, await HoldCountAsync(itemId));
    }

    [Fact]
    public async Task K3_availability_erisilemez_create_503_ve_hold_yok()
    {
        var customerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);
        var payment = new FakePayment();

        // Ölü port: süreç içi adaptation DB hatasını Unavailable'a eşlemeli (gRPC ağ hatası karşılığı).
        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(
                new CatalogHttpClient(hosts.Catalog.Client, NullLogger<CatalogHttpClient>.Instance),
                payment: payment,
                availabilityConnectionString:
                    "Host=127.0.0.1;Port=1;Database=availability;Username=availability;Password=x;Timeout=1");
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(
            BookingHttp.Create("DE", customerId.ToString(), Guid.NewGuid().ToString(),
                BookingHttp.CreateBody(
                    Guid.Parse("11111111-1111-1111-1111-111111111101"), start, end)));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var problem = await BookingHttp.ReadJsonAsync(response);
        Assert.Equal(BookingErrors.AvailabilityUnavailable, BookingHttp.Code(problem));
        Assert.Equal(0, payment.AuthorizeCalls);
    }

    private WebApplicationFactory<Program> CreateFactory(FakePayment payment)
        => new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(
                new CatalogHttpClient(hosts.Catalog.Client, NullLogger<CatalogHttpClient>.Instance),
                payment: payment,
                availabilityConnectionString: hosts.Availability.ConnectionString);

    private async Task<string?> HoldScalarAsync(Guid holdId, string column)
    {
        await using var connection = new NpgsqlConnection(hosts.Availability.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(
            $"SELECT {column}::text FROM holds WHERE id = @id",
            connection);
        command.Parameters.AddWithValue("id", holdId);

        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private async Task<long> HoldCountAsync(Guid itemId)
    {
        await using var connection = new NpgsqlConnection(hosts.Availability.ConnectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM holds WHERE item_id = @id",
            connection);
        command.Parameters.AddWithValue("id", itemId);

        return (long)(await command.ExecuteScalarAsync())!;
    }
}
