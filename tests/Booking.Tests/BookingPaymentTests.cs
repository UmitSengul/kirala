using System.Net;
using System.Text.Json;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Tests.Infrastructure;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Kirala.Contracts.Availability.V1;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using AvailabilityPeriod = Kirala.Contracts.Availability.V1.Period;

namespace Booking.Tests;

/// <summary>
/// P5-B §3: AC-13…AC-16. Booking gerçek Payment TestServer'ına (ve AC-13'te gerçek
/// Availability/Catalog'a) bağlanır; fake yalnız eski birim testlerde kalır.
/// </summary>
[Collection("booking-db")]
public sealed class BookingPaymentTests(BookingFixture fixture, PaymentIntegrationHosts hosts)
    : IClassFixture<PaymentIntegrationHosts>
{
    private const string PaymentBaseUrl = "http://payment";

    [Fact]
    public async Task AC_13_gercek_payment_ile_create()
    {
        var customerId = Guid.NewGuid();
        var idempotencyKey = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);

        using var channel = CreateChannel();
        var availability = CreateAvailabilityGateway(channel);
        var catalog = CreateCatalogClient();

        using var factory = CreateFactory(
            catalog,
            availability,
            primaryHandler: () => hosts.Payment.Server.CreateHandler());
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(
            CreateRequest(PaymentIntegrationHosts.DeItemId, customerId, idempotencyKey, start, end));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await BookingHttp.ReadJsonAsync(response);
        var bookingId = BookingHttp.BookingId(body);

        Assert.Equal("Confirmed", BookingHttp.Status(body));
        Assert.Equal(45.00m, body.RootElement.GetProperty("total").GetProperty("amount").GetDecimal());
        Assert.Equal("EUR", body.RootElement.GetProperty("total").GetProperty("currency").GetString());

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(BookingStatus.Confirmed, stored.Status);
        Assert.NotNull(stored.HoldId);
        Assert.False(string.IsNullOrWhiteSpace(stored.PaymentReference));

        var payment = await hosts.Payment.FindPaymentByBookingAsync(bookingId);

        Assert.NotNull(payment);
        Assert.Equal("captured", payment!.Status);
        Assert.Equal(45.00m, payment.Amount);
        Assert.Equal("EUR", payment.Currency);
        Assert.Equal(stored.PaymentReference, payment.Id.ToString());
        Assert.Equal(PaymentIdempotency.Authorize(bookingId), payment.IdempotencyKey);

        Assert.Equal("confirmed", await HoldScalarAsync(stored.HoldId!.Value, "status"));

        // Onaylı rezervasyon aralığı kapatır.
        Assert.False(await IsAvailableAsync(channel, PaymentIntegrationHosts.DeItemId, start, end));
    }

    [Fact]
    public async Task AC_14_tahsilat_hatasi_telafi()
    {
        var customerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);

        using var channel = CreateChannel();
        var availability = CreateAvailabilityGateway(channel);
        var catalog = CreateCatalogClient();

        using var factory = CreateFactory(
            catalog,
            availability,
            primaryHandler: () => hosts.Payment.Server.CreateHandler(),
            messageHandler: () => new PaymentSimulationHandler("timeout", "/capture"));
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(
            CreateRequest(PaymentIntegrationHosts.DeItemId2, customerId, Guid.NewGuid(), start, end));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var problem = await BookingHttp.ReadJsonAsync(response);
        Assert.Equal(BookingErrors.PaymentUnavailable, BookingHttp.Code(problem));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.CustomerId == customerId);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PaymentUnavailable, stored.CancellationReason);
        Assert.NotNull(stored.PaymentReference);
        Assert.NotNull(stored.HoldId);

        var payment = await hosts.Payment.FindPaymentByBookingAsync(stored.Id);

        Assert.NotNull(payment);
        Assert.Equal("voided", payment!.Status);
        Assert.Equal(stored.PaymentReference, payment.Id.ToString());

        // Hold onaylanmıştı; capture hatasında CancelReservation ile bırakılır.
        Assert.Equal("cancelled", await HoldScalarAsync(stored.HoldId!.Value, "status"));
        Assert.True(await IsAvailableAsync(
            channel, PaymentIntegrationHosts.DeItemId2, start, end));

        // payment.captured olayı yazılmadı (capture sağlayıcı zaman aşımında geri alındı).
        var outbox = await hosts.Payment.GetOutboxPayloadsAsync();
        Assert.False(HasOutboxEvent(outbox, "payment.captured", payment.Id));
    }

    [Fact]
    public async Task AC_15_iptal_iade_idempotent()
    {
        var customerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);

        using var channel = CreateChannel();
        var availability = CreateAvailabilityGateway(channel);
        var catalog = CreateCatalogClient();

        using var factory = CreateFactory(
            catalog,
            availability,
            primaryHandler: () => hosts.Payment.Server.CreateHandler());
        using var client = factory.CreateClient();

        using var createResponse = await client.SendAsync(
            CreateRequest(PaymentIntegrationHosts.DeItemId3, customerId, Guid.NewGuid(), start, end));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using var createdBody = await BookingHttp.ReadJsonAsync(createResponse);
        var bookingId = BookingHttp.BookingId(createdBody);

        var captured = await hosts.Payment.FindPaymentByBookingAsync(bookingId);
        Assert.NotNull(captured);
        Assert.Equal("captured", captured!.Status);

        using var cancelResponse = await client.SendAsync(
            BookingHttp.Cancel(bookingId, customerId.ToString()));

        Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);

        using var cancelledBody = await BookingHttp.ReadJsonAsync(cancelResponse);
        Assert.Equal("Cancelled", BookingHttp.Status(cancelledBody));

        var refunded = await hosts.Payment.FindPaymentByBookingAsync(bookingId);
        Assert.NotNull(refunded);
        Assert.Equal("refunded", refunded!.Status);

        var refunds = await hosts.Payment.GetRefundsAsync(refunded.Id);
        Assert.Single(refunds);
        Assert.Equal("refunded", refunds[0].Status);
        Assert.Equal(90.00m, refunds[0].Amount);
        Assert.Equal("EUR", refunds[0].Currency);
        Assert.Equal("customer_cancelled", refunds[0].Reason);
        Assert.Equal(PaymentIdempotency.Refund(bookingId), refunds[0].IdempotencyKey);

        await using (var db = fixture.CreateDbContext())
        {
            var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

            Assert.Equal(BookingStatus.Cancelled, stored.Status);
            Assert.Equal(CancellationReasons.CustomerCancelled, stored.CancellationReason);
            Assert.Equal("cancelled", await HoldScalarAsync(stored.HoldId!.Value, "status"));
        }

        Assert.True(await IsAvailableAsync(
            channel, PaymentIntegrationHosts.DeItemId3, start, end));

        var outbox = await hosts.Payment.GetOutboxPayloadsAsync();
        Assert.True(HasOutboxEvent(outbox, "payment.refunded", refunded.Id));

        // İkinci iptal: 200, aynı sonuç; ikinci iade yok.
        using var secondCancel = await client.SendAsync(
            BookingHttp.Cancel(bookingId, customerId.ToString()));

        Assert.Equal(HttpStatusCode.OK, secondCancel.StatusCode);

        using var secondBody = await BookingHttp.ReadJsonAsync(secondCancel);
        Assert.Equal("Cancelled", BookingHttp.Status(secondBody));

        var stillRefunded = await hosts.Payment.FindPaymentByBookingAsync(bookingId);
        Assert.NotNull(stillRefunded);
        Assert.Equal("refunded", stillRefunded!.Status);

        var afterSecond = await hosts.Payment.GetRefundsAsync(stillRefunded.Id);
        Assert.Single(afterSecond);
        Assert.Equal(refunds[0].Id, afterSecond[0].Id);
    }

    [Fact]
    public async Task AC_16_payment_erisilemez()
    {
        var customerId = Guid.NewGuid();
        var start = TimeProvider.System.GetUtcNow().AddDays(2);
        var end = start.AddHours(2);

        using var channel = CreateChannel();
        var availability = CreateAvailabilityGateway(channel);
        var catalog = CreateCatalogClient();

        // Ölü port: bağlantı reddedilir; istemci timeout kadar beklemeden Unavailable döner.
        using var factory = CreateFactory(
            catalog,
            availability,
            paymentBaseUrl: "http://127.0.0.1:1");
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(
            CreateRequest(PaymentIntegrationHosts.DeItemId4, customerId, Guid.NewGuid(), start, end));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        using var problem = await BookingHttp.ReadJsonAsync(response);
        Assert.Equal(BookingErrors.PaymentUnavailable, BookingHttp.Code(problem));

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.CustomerId == customerId);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.PaymentUnavailable, stored.CancellationReason);
        Assert.Null(stored.PaymentReference);
        Assert.NotNull(stored.HoldId);

        // Hold açık kalmaz: authorize başarısızken ReleaseHold ile bırakılır.
        Assert.Equal("released", await HoldScalarAsync(stored.HoldId!.Value, "status"));
        Assert.True(await IsAvailableAsync(
            channel, PaymentIntegrationHosts.DeItemId4, start, end));
    }

    [Fact]
    public async Task AC_15_iade_hatasi_502_ve_compensation_failed()
    {
        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment { FailRefund = true };
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        using var factory = new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability, payment, clock);
        using var client = factory.CreateClient();

        using var createResponse = await client.SendAsync(BookingHttp.Create(
            "DE",
            customerId.ToString(),
            Guid.NewGuid().ToString(),
            BookingHttp.CreateBody(itemId, start, end)));

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        using var createdBody = await BookingHttp.ReadJsonAsync(createResponse);
        var bookingId = BookingHttp.BookingId(createdBody);

        using var cancelResponse = await client.SendAsync(
            BookingHttp.Cancel(bookingId, customerId.ToString()));

        Assert.Equal(HttpStatusCode.BadGateway, cancelResponse.StatusCode);

        using var problem = await BookingHttp.ReadJsonAsync(cancelResponse);
        Assert.Equal(BookingErrors.PaymentRefundFailed, BookingHttp.Code(problem));

        // İade başarısız olsa da iptal ve envanter bırakma tamamlanır; hata olayı yazılır.
        Assert.Equal(1, payment.RefundCalls);
        Assert.Equal(1, availability.CancelReservationCalls);

        await using var db = fixture.CreateDbContext();
        var stored = await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(CancellationReasons.CustomerCancelled, stored.CancellationReason);

        var failures = await db.BookingEvents
            .AsNoTracking()
            .Where(entity => entity.BookingId == bookingId
                && entity.Type == BookingEvents.CompensationFailedType)
            .ToListAsync();

        Assert.Single(failures);

        using var document = JsonDocument.Parse(failures[0].Payload);
        Assert.Equal(
            "refund_payment",
            document.RootElement.GetProperty("payload").GetProperty("step").GetString());
    }

    private static HttpRequestMessage CreateRequest(
        Guid itemId,
        Guid customerId,
        Guid idempotencyKey,
        DateTimeOffset start,
        DateTimeOffset end)
        => BookingHttp.Create(
            "DE",
            customerId.ToString(),
            idempotencyKey.ToString(),
            BookingHttp.CreateBody(itemId, start, end));

    private WebApplicationFactory<Program> CreateFactory(
        ICatalogClient catalog,
        IAvailabilityGateway availability,
        Func<HttpMessageHandler>? primaryHandler = null,
        Func<DelegatingHandler>? messageHandler = null,
        string paymentBaseUrl = PaymentBaseUrl)
        => new BookingApiFactory(fixture.Database.ConnectionString)
            .WithPorts(catalog, availability)
            .WithRealPayment(paymentBaseUrl, primaryHandler, messageHandler);

    private GrpcChannel CreateChannel()
        => GrpcChannel.ForAddress(
            hosts.Availability.Server.BaseAddress,
            new GrpcChannelOptions { HttpHandler = hosts.Availability.Server.CreateHandler() });

    private static AvailabilityGrpcGateway CreateAvailabilityGateway(GrpcChannel channel)
        => new(channel, TimeProvider.System, NullLogger<AvailabilityGrpcGateway>.Instance);

    private CatalogHttpClient CreateCatalogClient()
        => new(hosts.Catalog.Client, NullLogger<CatalogHttpClient>.Instance);

    private async Task<bool> IsAvailableAsync(
        GrpcChannel channel,
        Guid itemId,
        DateTimeOffset start,
        DateTimeOffset end)
    {
        var client = new AvailabilityService.AvailabilityServiceClient(channel);

        var response = await client.CheckAvailabilityAsync(
            new CheckAvailabilityRequest
            {
                ItemId = itemId.ToString(),
                Period = new AvailabilityPeriod
                {
                    Start = Timestamp.FromDateTimeOffset(start),
                    End = Timestamp.FromDateTimeOffset(end),
                },
            },
            new CallOptions(
                deadline: TimeProvider.System.GetUtcNow().UtcDateTime.AddSeconds(10)));

        return response.Available;
    }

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

    private static bool HasOutboxEvent(
        IEnumerable<string> payloads,
        string type,
        Guid paymentId)
    {
        foreach (var payload in payloads)
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;

            if (!root.TryGetProperty("type", out var typeElement)
                || typeElement.GetString() != type
                || !root.TryGetProperty("payload", out var body)
                || !body.TryGetProperty("paymentId", out var idElement)
                || !idElement.TryGetGuid(out var id))
            {
                continue;
            }

            if (id == paymentId)
            {
                return true;
            }
        }

        return false;
    }
}
