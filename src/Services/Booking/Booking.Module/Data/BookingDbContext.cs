using Booking.Api.Booking;
using Microsoft.EntityFrameworkCore;
using BookingEntity = global::Booking.Api.Booking.Booking;

namespace Booking.Api.Data;

public sealed class BookingDbContext(DbContextOptions<BookingDbContext> options) : DbContext(options)
{
    public DbSet<BookingEntity> Bookings => Set<BookingEntity>();

    public DbSet<BookingEvent> BookingEvents => Set<BookingEvent>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<RefundRequest> RefundRequests => Set<RefundRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureBooking(modelBuilder);
        ConfigureBookingEvent(modelBuilder);
        ConfigureOutbox(modelBuilder);
        ConfigureRefundRequest(modelBuilder);
    }

    private static void ConfigureBooking(ModelBuilder modelBuilder)
    {
        var booking = modelBuilder.Entity<BookingEntity>();

        booking.ToTable("bookings", table =>
        {
            table.HasCheckConstraint("ck_bookings_period", "period_end > period_start");
            table.HasCheckConstraint("ck_bookings_days", "days between 1 and 90");
        });

        booking.HasKey(entity => entity.Id);

        booking.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        booking.Property(entity => entity.CustomerId).HasColumnName("customer_id");
        booking.Property(entity => entity.ItemId).HasColumnName("item_id");
        booking.Property(entity => entity.VendorId).HasColumnName("vendor_id");
        booking.Property(entity => entity.Market).HasColumnName("market").HasColumnType("text").IsRequired();
        booking.Property(entity => entity.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
        booking.Property(entity => entity.DailyAmount).HasColumnName("daily_amount").HasPrecision(18, 2);
        booking.Property(entity => entity.Days).HasColumnName("days");
        booking.Property(entity => entity.TotalAmount).HasColumnName("total_amount").HasPrecision(18, 2);
        booking.Property(entity => entity.PeriodStart).HasColumnName("period_start").HasColumnType("timestamptz");
        booking.Property(entity => entity.PeriodEnd).HasColumnName("period_end").HasColumnType("timestamptz");
        booking.Property(entity => entity.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasConversion(
                status => ToDatabase(status),
                value => FromDatabase(value))
            .IsRequired();
        booking.Property(entity => entity.HoldId).HasColumnName("hold_id");
        booking.Property(entity => entity.PaymentReference).HasColumnName("payment_reference").HasColumnType("text");
        booking.Property(entity => entity.CancellationReason).HasColumnName("cancellation_reason").HasColumnType("text");
        booking.Property(entity => entity.IdempotencyKey).HasColumnName("idempotency_key");
        booking.Property(entity => entity.RequestHash).HasColumnName("request_hash").HasColumnType("text").IsRequired();
        booking.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        booking.Property(entity => entity.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");

        // D-P3-6: aynı müşteri + anahtar tek satır; eşzamanlı yarışta 23505 → replay.
        booking.HasIndex(entity => new { entity.CustomerId, entity.IdempotencyKey })
            .IsUnique()
            .HasDatabaseName("ux_bookings_customer_idempotency_key");
    }

    private static void ConfigureBookingEvent(ModelBuilder modelBuilder)
    {
        var bookingEvent = modelBuilder.Entity<BookingEvent>();

        bookingEvent.ToTable("booking_events");
        bookingEvent.HasKey(entity => entity.Id);
        bookingEvent.Property(entity => entity.Id).HasColumnName("id");
        bookingEvent.Property(entity => entity.BookingId).HasColumnName("booking_id");
        bookingEvent.Property(entity => entity.Type).HasColumnName("type").HasColumnType("text").IsRequired();
        bookingEvent.Property(entity => entity.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        bookingEvent.Property(entity => entity.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");

        bookingEvent.HasIndex(entity => entity.BookingId)
            .HasDatabaseName("ix_booking_events_booking_id");
    }

    private static void ConfigureOutbox(ModelBuilder modelBuilder)
    {
        var outbox = modelBuilder.Entity<OutboxMessage>();

        outbox.ToTable("outbox");
        outbox.HasKey(entity => entity.Id);
        outbox.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        outbox.Property(entity => entity.Type).HasColumnName("type").HasColumnType("text").IsRequired();
        outbox.Property(entity => entity.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        outbox.Property(entity => entity.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
        outbox.Property(entity => entity.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        outbox.Property(entity => entity.Attempts).HasColumnName("attempts").HasDefaultValue(0);
    }

    private static void ConfigureRefundRequest(ModelBuilder modelBuilder)
    {
        var refund = modelBuilder.Entity<RefundRequest>();

        refund.ToTable("refund_requests");
        refund.HasKey(entity => entity.Id);
        refund.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        refund.Property(entity => entity.BookingId).HasColumnName("booking_id");
        refund.Property(entity => entity.PaymentReference)
            .HasColumnName("payment_reference")
            .HasColumnType("text")
            .IsRequired();
        refund.Property(entity => entity.Amount).HasColumnName("amount").HasPrecision(18, 2);
        refund.Property(entity => entity.Currency).HasColumnName("currency").HasColumnType("text").IsRequired();
        refund.Property(entity => entity.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasConversion(
                status => ToDatabaseRefundStatus(status),
                value => FromDatabaseRefundStatus(value))
            .IsRequired();
        refund.Property(entity => entity.Attempts).HasColumnName("attempts").HasDefaultValue(0);
        refund.Property(entity => entity.IdempotencyKey).HasColumnName("idempotency_key");
        refund.Property(entity => entity.LastError).HasColumnName("last_error").HasColumnType("text");
        refund.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        refund.Property(entity => entity.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        refund.Property(entity => entity.NextAttemptAt)
            .HasColumnName("next_attempt_at")
            .HasColumnType("timestamptz");

        // D-P18-5: aynı booking için ikinci iade satırı oluşmaz.
        refund.HasIndex(entity => entity.BookingId)
            .IsUnique()
            .HasDatabaseName("ux_refund_requests_booking_id");

        // Reaper seçimi: status='pending' AND next_attempt_at <= now.
        refund.HasIndex(entity => new { entity.Status, entity.NextAttemptAt })
            .HasDatabaseName("ix_refund_requests_status_next_attempt_at");
    }

    private static string ToDatabaseRefundStatus(RefundRequestStatus status) => status switch
    {
        RefundRequestStatus.Pending => "pending",
        RefundRequestStatus.Done => "done",
        RefundRequestStatus.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Bilinmeyen iade durumu."),
    };

    private static RefundRequestStatus FromDatabaseRefundStatus(string value) => value switch
    {
        "pending" => RefundRequestStatus.Pending,
        "done" => RefundRequestStatus.Done,
        "failed" => RefundRequestStatus.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Bilinmeyen iade durumu."),
    };

    private static string ToDatabase(BookingStatus status) => status switch
    {
        BookingStatus.PendingPayment => "pending_payment",
        BookingStatus.Confirmed => "confirmed",
        BookingStatus.PickedUp => "picked_up",
        BookingStatus.Returned => "returned",
        BookingStatus.Completed => "completed",
        BookingStatus.Cancelled => "cancelled",
        BookingStatus.Expired => "expired",
        BookingStatus.LateReturned => "late_returned",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Bilinmeyen booking durumu."),
    };

    private static BookingStatus FromDatabase(string value) => value switch
    {
        "pending_payment" => BookingStatus.PendingPayment,
        "confirmed" => BookingStatus.Confirmed,
        "picked_up" => BookingStatus.PickedUp,
        "returned" => BookingStatus.Returned,
        "completed" => BookingStatus.Completed,
        "cancelled" => BookingStatus.Cancelled,
        "expired" => BookingStatus.Expired,
        "late_returned" => BookingStatus.LateReturned,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Bilinmeyen booking durumu."),
    };
}
