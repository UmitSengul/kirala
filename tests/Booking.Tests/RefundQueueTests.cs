using System.Net;
using System.Text;
using Booking.Api.Booking;
using Booking.Api.Booking.Clients;
using Booking.Api.Booking.Payments;
using Booking.Api.Booking.Ports;
using Booking.Api.Data;
using Booking.Api.Reaper;
using Booking.Tests.Infrastructure;
using Kirala.Contracts.Payment;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BookingEntity = Booking.Api.Booking.Booking;

namespace Booking.Tests;

/// <summary>
/// P18 (AC-1…AC-5): iptal transaction'ında kalıcı iade niyeti, senkron iade + <c>RefundReaper</c>.
/// Gerçek Postgres + <see cref="FakeTimeProvider"/> + fake Payment; arka plan döngüsü testlerde kapalı,
/// <c>RunOnceAsync</c> doğrudan çağrılır.
/// </summary>
[Collection("booking-db")]
public class RefundQueueTests(BookingFixture fixture)
{
    [Fact]
    public async Task AC_1_iptal_ayni_transaction_iade_niyeti_yazar()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment { FailRefund = true };
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, clock, catalog, availability, payment);

        var created = await service.CreateAsync(
            new CreateBookingRequest(customerId, Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(created.IsSuccess);

        var bookingId = created.Value!.Booking.Id;
        var paymentReference = created.Value.Booking.PaymentReference;
        Assert.False(string.IsNullOrWhiteSpace(paymentReference));

        // İade çağrısı başarısız: yanıt mevcut sözleşmede 502/refund_failed kalır; niyet kalıcıdır.
        var cancelled = await service.CancelAsync(bookingId, customerId);

        Assert.False(cancelled.IsSuccess);
        Assert.Equal(BookingErrors.PaymentRefundFailed, cancelled.Error);
        Assert.Equal(1, payment.RefundCalls);

        await using var verifyDb = fixture.CreateDbContext();
        var stored = await verifyDb.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == bookingId);

        Assert.Equal(BookingStatus.Cancelled, stored.Status);

        var refund = await verifyDb.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == bookingId);

        Assert.Equal(RefundRequestStatus.Pending, refund.Status);
        Assert.Equal(paymentReference, refund.PaymentReference);
        Assert.Equal(45.00m, refund.Amount);
        Assert.Equal("EUR", refund.Currency);
        Assert.Equal(0, refund.Attempts);
        Assert.Equal("unavailable", refund.LastError);
        Assert.Equal(clock.GetUtcNow(), refund.NextAttemptAt);
        Assert.Equal(clock.GetUtcNow(), refund.CreatedAt);
        Assert.Equal(PaymentIdempotency.Refund(bookingId), refund.IdempotencyKey);

        // Senkron iade de satırdaki anahtarı kullanır.
        Assert.Equal([refund.IdempotencyKey.ToString()], payment.RefundIdempotencyKeys);
        Assert.Equal([paymentReference!], payment.RefundReferences);

        // Aynı booking ikinci kez iptal: tek satır, tek iade (unique + terminal kısa devre).
        var second = await service.CancelAsync(bookingId, customerId);

        Assert.True(second.IsSuccess);
        Assert.Equal(1, await verifyDb.RefundRequests.CountAsync(candidate => candidate.BookingId == bookingId));
        Assert.Equal(1, payment.RefundCalls);
    }

    [Fact]
    public async Task AC_1_iptal_commit_duserse_iade_satiri_da_yazilmaz()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        var seeded = NewBooking(BookingStatus.Confirmed, paymentReference: Guid.NewGuid().ToString());

        await SeedAsync(seeded);

        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseNpgsql(fixture.Database.ConnectionString)
            .AddInterceptors(new OutboxInsertFailingInterceptor())
            .Options;

        await using var failingDb = new BookingDbContext(options);
        var service = fixture.CreateService(
            failingDb, clock, new FakeCatalog(), new FakeAvailability(), payment);

        await Assert.ThrowsAnyAsync<Exception>(
            () => service.CancelAsync(seeded.Id, seeded.CustomerId));

        await using var verifyDb = fixture.CreateDbContext();
        var stored = await verifyDb.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == seeded.Id);

        // Aynı transaction: durum, olay/outbox ve iade satırı birlikte geri alındı.
        Assert.Equal(BookingStatus.Confirmed, stored.Status);
        Assert.False(await verifyDb.RefundRequests.AsNoTracking()
            .AnyAsync(candidate => candidate.BookingId == seeded.Id));
        Assert.False(await verifyDb.BookingEvents.AsNoTracking()
            .AnyAsync(candidate => candidate.BookingId == seeded.Id));
        Assert.Equal(0, payment.RefundCalls);
    }

    [Fact]
    public async Task AC_1_pending_payment_iptalinde_iade_satiri_yok()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        var seeded = NewBooking(BookingStatus.PendingPayment);

        await SeedAsync(seeded);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(
            db, clock, new FakeCatalog(), new FakeAvailability(), payment);

        var result = await service.CancelAsync(seeded.Id, seeded.CustomerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(BookingStatus.Cancelled, result.Value!.Status);
        Assert.Equal(0, payment.RefundCalls);

        await using var verifyDb = fixture.CreateDbContext();

        Assert.False(await verifyDb.RefundRequests.AsNoTracking()
            .AnyAsync(candidate => candidate.BookingId == seeded.Id));
    }

    [Fact]
    public async Task AC_2_reaper_pending_satiri_tamamlar()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        var paymentReference = Guid.NewGuid().ToString();
        var booking = NewBooking(BookingStatus.Cancelled, paymentReference: paymentReference);
        var refund = NewRefundRequest(booking, clock.GetUtcNow());

        await SeedAsync(booking, refund);

        await using var provider = fixture.BuildRefundReaperServiceProvider(clock, payment);
        var reaper = provider.GetRequiredService<RefundReaper>();

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Done, stored.Status);
        Assert.Equal(0, stored.Attempts);
        Assert.Null(stored.LastError);
        Assert.Equal(clock.GetUtcNow(), stored.UpdatedAt);
        Assert.Equal(1, payment.RefundCalls);
        Assert.Equal([refund.IdempotencyKey.ToString()], payment.RefundIdempotencyKeys);
        Assert.Equal([paymentReference], payment.RefundReferences);

        // Booking durumu reaper tarafından değiştirilmez; iptal zaten commit edilmişti.
        Assert.Equal(
            BookingStatus.Cancelled,
            (await db.Bookings.AsNoTracking().SingleAsync(candidate => candidate.Id == booking.Id)).Status);
    }

    [Fact]
    public async Task AC_2_409_invalid_transition_done_sayilir()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        payment.EnqueueRefund(new RefundOutcome.AlreadyRefunded());
        var booking = NewBooking(BookingStatus.Cancelled, paymentReference: Guid.NewGuid().ToString());
        var refund = NewRefundRequest(booking, clock.GetUtcNow());

        await SeedAsync(booking, refund);

        await using var provider = fixture.BuildRefundReaperServiceProvider(clock, payment);
        var reaper = provider.GetRequiredService<RefundReaper>();

        // D-P18-6: ödeme zaten iade edilmiş → idempotent kapanış.
        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Done, stored.Status);
        Assert.Null(stored.LastError);
        Assert.Equal(1, payment.RefundCalls);
    }

    [Theory]
    [InlineData(RefundMapping.AlreadyRefunded)]
    [InlineData(RefundMapping.InvalidTransition)]
    [InlineData(RefundMapping.Unavailable)]
    public async Task AC_2_iade_sonucu_booking_outcome_eşlemesi(RefundMapping mapping)
    {
        // K4: HTTP 409 kodu ayrımı yerini sözleşme sonucu → Booking outcome eşlemesine bıraktı;
        // yalnız "zaten iade edilmiş" done sayılır, diğerleri gerçek hatadır (D-P18-6).
        var service = new FakePaymentService
        {
            Refund = _ => Task.FromResult<PaymentRefundResult>(mapping switch
            {
                RefundMapping.AlreadyRefunded => new PaymentRefundResult.AlreadyRefunded(),
                RefundMapping.InvalidTransition => new PaymentRefundResult.InvalidTransition(),
                _ => new PaymentRefundResult.Unavailable(),
            }),
        };

        var gateway = InProcessPaymentGatewayFactory.Create(service);

        var outcome = await gateway.RefundAsync(
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString());

        switch (mapping)
        {
            case RefundMapping.AlreadyRefunded:
                Assert.IsType<RefundOutcome.AlreadyRefunded>(outcome);
                break;
            case RefundMapping.InvalidTransition:
                Assert.IsType<RefundOutcome.InvalidTransition>(outcome);
                break;
            default:
                Assert.IsType<RefundOutcome.Unavailable>(outcome);
                break;
        }
    }

    [Fact]
    public async Task AC_2_batch_ve_bos_tur_siniri()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        var now = clock.GetUtcNow();

        var bookings = Enumerable.Range(0, 3)
            .Select(index => NewBooking(
                BookingStatus.Cancelled,
                paymentReference: Guid.NewGuid().ToString(),
                createdAt: now.AddSeconds(index)))
            .ToArray();

        await using (var seedDb = fixture.CreateDbContext())
        {
            foreach (var booking in bookings)
            {
                seedDb.Bookings.Add(booking);
                seedDb.RefundRequests.Add(NewRefundRequest(booking, now));
            }

            await seedDb.SaveChangesAsync();
        }

        await using var provider = fixture.BuildRefundReaperServiceProvider(
            clock, payment, new RefundReaperOptions { Enabled = false, BatchSize = 2 });
        var reaper = provider.GetRequiredService<RefundReaper>();

        Assert.Equal(2, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        // Boş tur (0 satır) yan etkisiz.
        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(3, payment.RefundCalls);

        await using var db = fixture.CreateDbContext();

        Assert.Equal(
            3,
            await db.RefundRequests.AsNoTracking()
                .CountAsync(candidate => candidate.Status == RefundRequestStatus.Done));
    }

    [Fact]
    public async Task AC_3_iki_tur_tek_iade()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        var booking = NewBooking(BookingStatus.Cancelled, paymentReference: Guid.NewGuid().ToString());
        var refund = NewRefundRequest(booking, clock.GetUtcNow());

        await SeedAsync(booking, refund);

        await using var provider = fixture.BuildRefundReaperServiceProvider(clock, payment);
        var reaper = provider.GetRequiredService<RefundReaper>();

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));

        // Zaman ilerlese de done satır tekrar işlenmez.
        clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, payment.RefundCalls);

        await using var db = fixture.CreateDbContext();
        var stored = await db.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Done, stored.Status);
    }

    [Fact]
    public async Task AC_4_503_backoff_ve_sonra_basari()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment();
        payment.EnqueueRefund(
            new RefundOutcome.Unavailable(),
            new RefundOutcome.Unavailable(),
            new RefundOutcome.Refunded("refund_test"));
        var booking = NewBooking(BookingStatus.Cancelled, paymentReference: Guid.NewGuid().ToString());
        var refund = NewRefundRequest(booking, clock.GetUtcNow());

        await SeedAsync(booking, refund);

        await using var provider = fixture.BuildRefundReaperServiceProvider(
            clock,
            payment,
            new RefundReaperOptions
            {
                Enabled = false,
                BatchSize = 20,
                MaxAttempts = 3,
                BaseDelaySeconds = 30,
                MaxDelaySeconds = 3600,
            });
        var reaper = provider.GetRequiredService<RefundReaper>();

        // 1. hata → attempts=1, backoff 2^1 × 30 = 60 sn.
        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var first = await db.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Pending, first.Status);
        Assert.Equal(1, first.Attempts);
        Assert.Equal("unavailable", first.LastError);
        Assert.Equal(clock.GetUtcNow().AddSeconds(60), first.NextAttemptAt);

        // Zamanı gelmeden ikinci tur satırı işlemez.
        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, payment.RefundCalls);

        // 2. hata → attempts=2, backoff 2^2 × 30 = 120 sn.
        clock.Advance(TimeSpan.FromSeconds(60));

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using (var secondDb = fixture.CreateDbContext())
        {
            var second = await secondDb.RefundRequests.AsNoTracking()
                .SingleAsync(candidate => candidate.BookingId == booking.Id);

            Assert.Equal(2, second.Attempts);
            Assert.Equal(clock.GetUtcNow().AddSeconds(120), second.NextAttemptAt);
        }

        // 3. deneme başarılı → done (MaxAttempts=3 sınırında).
        clock.Advance(TimeSpan.FromSeconds(120));

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var finalDb = fixture.CreateDbContext();
        var done = await finalDb.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Done, done.Status);
        Assert.Equal(2, done.Attempts);
        Assert.Null(done.LastError);
        Assert.Equal(3, payment.RefundCalls);
        Assert.Equal(
            [refund.IdempotencyKey.ToString(), refund.IdempotencyKey.ToString(), refund.IdempotencyKey.ToString()],
            payment.RefundIdempotencyKeys);
    }

    [Fact]
    public async Task AC_4_max_attempts_bir_ile_hemen_failed_ve_log()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var logs = new RecordingLoggerProvider();
        var payment = new FakePayment { FailRefund = true };
        var booking = NewBooking(BookingStatus.Cancelled, paymentReference: Guid.NewGuid().ToString());
        var refund = NewRefundRequest(booking, clock.GetUtcNow());

        await SeedAsync(booking, refund);

        await using var provider = fixture.BuildRefundReaperServiceProvider(
            clock,
            payment,
            new RefundReaperOptions
            {
                Enabled = false,
                BatchSize = 20,
                MaxAttempts = 1,
                BaseDelaySeconds = 30,
                MaxDelaySeconds = 3600,
            },
            logs);
        var reaper = provider.GetRequiredService<RefundReaper>();

        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Failed, stored.Status);
        Assert.Equal(1, stored.Attempts);
        Assert.Equal("unavailable", stored.LastError);
        Assert.Contains(
            "refund.queue_exhausted",
            logs.Join(),
            StringComparison.Ordinal);
        Assert.Contains(booking.Id.ToString(), logs.Join(), StringComparison.Ordinal);

        // failed satır tekrar denenmez.
        clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, payment.RefundCalls);
    }

    [Fact]
    public async Task AC_4_backoff_ust_sinir_uygulanir()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var payment = new FakePayment { FailRefund = true };
        var booking = NewBooking(BookingStatus.Cancelled, paymentReference: Guid.NewGuid().ToString());
        var refund = NewRefundRequest(booking, clock.GetUtcNow(), attempts: 6);

        await SeedAsync(booking, refund);

        await using var provider = fixture.BuildRefundReaperServiceProvider(
            clock,
            payment,
            new RefundReaperOptions
            {
                Enabled = false,
                BatchSize = 20,
                MaxAttempts = 10,
                BaseDelaySeconds = 30,
                MaxDelaySeconds = 3600,
            });
        var reaper = provider.GetRequiredService<RefundReaper>();

        // 2^7 × 30 = 3840 sn > cap; cap 3600 sn uygulanır.
        Assert.Equal(1, await reaper.RunOnceAsync(CancellationToken.None));

        await using var db = fixture.CreateDbContext();
        var stored = await db.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == booking.Id);

        Assert.Equal(RefundRequestStatus.Pending, stored.Status);
        Assert.Equal(7, stored.Attempts);
        Assert.Equal(clock.GetUtcNow().AddSeconds(3600), stored.NextAttemptAt);
    }

    [Fact]
    public async Task AC_5_mutlu_yol_degismez_ve_ekstra_tur_yok()
    {
        await ClearRefundQueueAsync();

        var clock = fixture.CreateClock();
        var catalog = new FakeCatalog();
        var availability = new FakeAvailability();
        var payment = new FakePayment();
        var itemId = catalog.AddItem("DE", 45.00m, "EUR");
        var customerId = Guid.NewGuid();
        var start = BookingFixture.Now.AddHours(1);
        var end = start.AddHours(2);

        await using var db = fixture.CreateDbContext();
        var service = fixture.CreateService(db, clock, catalog, availability, payment);

        var created = await service.CreateAsync(
            new CreateBookingRequest(customerId, Guid.NewGuid(), "DE", itemId, start, end));

        Assert.True(created.IsSuccess);

        var bookingId = created.Value!.Booking.Id;
        var cancelled = await service.CancelAsync(bookingId, customerId);

        // Mevcut sözleşme: 200 + Cancelled; iade tek çağrıda yapılır.
        Assert.True(cancelled.IsSuccess);
        Assert.Equal(BookingStatus.Cancelled, cancelled.Value!.Status);
        Assert.Equal(1, payment.RefundCalls);

        await using var verifyDb = fixture.CreateDbContext();
        var refund = await verifyDb.RefundRequests.AsNoTracking()
            .SingleAsync(candidate => candidate.BookingId == bookingId);

        Assert.Equal(RefundRequestStatus.Done, refund.Status);
        Assert.Equal(0, refund.Attempts);
        Assert.Null(refund.LastError);
        Assert.Equal(PaymentIdempotency.Refund(bookingId), refund.IdempotencyKey);
        Assert.Equal([refund.IdempotencyKey.ToString()], payment.RefundIdempotencyKeys);

        // Mutlu yolda reaper'a iş kalmaz; ekstra iade/gecikme yok.
        await using var provider = fixture.BuildRefundReaperServiceProvider(clock, payment);
        var reaper = provider.GetRequiredService<RefundReaper>();

        Assert.Equal(0, await reaper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(1, payment.RefundCalls);
    }

    /// <summary>
    /// Testler tek paylaşımlı Postgres kullanır; önceki testlerin <c>pending</c> satırları bu turda
    /// işlenmesin diye kuyruk her testin başında temizlenir (arka plan reaper'ı testlerde kapalı).
    /// </summary>
    private async Task ClearRefundQueueAsync()
    {
        await using var db = fixture.CreateDbContext();
        await db.RefundRequests.ExecuteDeleteAsync();
    }

    private async Task SeedAsync(BookingEntity booking, RefundRequest? refund = null)
    {
        await using var db = fixture.CreateDbContext();
        db.Bookings.Add(booking);

        if (refund is not null)
        {
            db.RefundRequests.Add(refund);
        }

        await db.SaveChangesAsync();
    }

    private static BookingEntity NewBooking(
        BookingStatus status,
        Guid? id = null,
        string? paymentReference = null,
        decimal totalAmount = 45.00m,
        DateTimeOffset? createdAt = null)
    {
        var now = createdAt ?? BookingFixture.Now;

        return new BookingEntity
        {
            Id = id ?? Guid.NewGuid(),
            CustomerId = Guid.NewGuid(),
            ItemId = Guid.NewGuid(),
            VendorId = Guid.NewGuid(),
            Market = "DE",
            Currency = "EUR",
            DailyAmount = totalAmount,
            Days = 1,
            TotalAmount = totalAmount,
            PeriodStart = BookingFixture.Now.AddHours(1),
            PeriodEnd = BookingFixture.Now.AddHours(3),
            Status = status,
            PaymentReference = paymentReference,
            IdempotencyKey = Guid.NewGuid(),
            RequestHash = "refund-seed",
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private static RefundRequest NewRefundRequest(
        BookingEntity booking,
        DateTimeOffset now,
        int attempts = 0)
        => new()
        {
            Id = Guid.NewGuid(),
            BookingId = booking.Id,
            PaymentReference = booking.PaymentReference ?? Guid.NewGuid().ToString(),
            Amount = booking.TotalAmount,
            Currency = booking.Currency,
            Status = RefundRequestStatus.Pending,
            Attempts = attempts,
            IdempotencyKey = PaymentIdempotency.Refund(booking.Id),
            LastError = null,
            CreatedAt = now,
            UpdatedAt = now,
            NextAttemptAt = now,
        };

    private sealed class StubHttpHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/problem+json"),
            });
    }
}

/// <summary>K4: iade sonucu eşleme senaryoları (eski HTTP 409 kod ayrımının karşılığı).</summary>
public enum RefundMapping
{
    AlreadyRefunded,
    InvalidTransition,
    Unavailable,
}
