using Microsoft.EntityFrameworkCore;
using Payment.Api.Payments;
using PaymentEntity = Payment.Api.Payments.Payment;

namespace Payment.Api.Data;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<PaymentEntity> Payments => Set<PaymentEntity>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigurePayment(modelBuilder);
        ConfigureRefund(modelBuilder);
        ConfigureOutbox(modelBuilder);
    }

    private static void ConfigurePayment(ModelBuilder modelBuilder)
    {
        var payment = modelBuilder.Entity<PaymentEntity>();

        payment.ToTable("payments", table =>
        {
            table.HasCheckConstraint("ck_payments_amount", "amount > 0");
            // D-P17-1: iade kümülatifi negatif olamaz ve başlangıç tutarını aşamaz.
            table.HasCheckConstraint(
                "ck_payments_refunded_amount",
                "refunded_amount >= 0 AND refunded_amount <= amount");
        });

        payment.HasKey(entity => entity.Id);

        payment.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        payment.Property(entity => entity.BookingId).HasColumnName("booking_id");
        payment.Property(entity => entity.CustomerId).HasColumnName("customer_id");
        payment.Property(entity => entity.Amount).HasColumnName("amount").HasPrecision(18, 2);
        payment.Property(entity => entity.RefundedAmount)
            .HasColumnName("refunded_amount")
            .HasPrecision(18, 2)
            .HasDefaultValue(0m)
            .IsRequired();
        payment.Property(entity => entity.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
        payment.Property(entity => entity.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasConversion(
                status => ToDatabase(status),
                value => FromDatabase(value))
            .IsRequired();
        payment.Property(entity => entity.ProviderReference)
            .HasColumnName("provider_reference")
            .HasColumnType("text");
        payment.Property(entity => entity.IdempotencyKey).HasColumnName("idempotency_key");
        payment.Property(entity => entity.RequestHash).HasColumnName("request_hash").HasColumnType("text").IsRequired();
        payment.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        payment.Property(entity => entity.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");

        // D-P5-5: aynı anahtar tek satır; eşzamanlı yarışta 23505 → replay.
        payment.HasIndex(entity => entity.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_payments_idempotency_key");
    }

    private static void ConfigureRefund(ModelBuilder modelBuilder)
    {
        var refund = modelBuilder.Entity<Refund>();

        refund.ToTable("refunds", table =>
            table.HasCheckConstraint("ck_refunds_amount", "amount > 0"));

        refund.HasKey(entity => entity.Id);

        refund.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        refund.Property(entity => entity.PaymentId).HasColumnName("payment_id");
        refund.Property(entity => entity.Amount).HasColumnName("amount").HasPrecision(18, 2);
        refund.Property(entity => entity.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
        refund.Property(entity => entity.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasConversion(
                status => ToDatabase(status),
                value => RefundStatusFromDatabase(value))
            .IsRequired();
        refund.Property(entity => entity.Reason).HasColumnName("reason").HasColumnType("text").IsRequired();
        refund.Property(entity => entity.IdempotencyKey).HasColumnName("idempotency_key");
        refund.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");

        // D-P5-5: ikinci iade aynı refundId döner; unique index yarışı çözer.
        refund.HasIndex(entity => entity.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_refunds_idempotency_key");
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

    private static string ToDatabase(PaymentStatus status) => status switch
    {
        PaymentStatus.Authorized => "authorized",
        PaymentStatus.Captured => "captured",
        PaymentStatus.Voided => "voided",
        PaymentStatus.PartiallyRefunded => "partially_refunded",
        PaymentStatus.Refunded => "refunded",
        PaymentStatus.Declined => "declined",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Bilinmeyen payment durumu."),
    };

    private static PaymentStatus FromDatabase(string value) => value switch
    {
        "authorized" => PaymentStatus.Authorized,
        "captured" => PaymentStatus.Captured,
        "voided" => PaymentStatus.Voided,
        "partially_refunded" => PaymentStatus.PartiallyRefunded,
        "refunded" => PaymentStatus.Refunded,
        "declined" => PaymentStatus.Declined,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Bilinmeyen payment durumu."),
    };

    private static string ToDatabase(RefundStatus status) => status switch
    {
        RefundStatus.Refunded => "refunded",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Bilinmeyen refund durumu."),
    };

    private static RefundStatus RefundStatusFromDatabase(string value) => value switch
    {
        "refunded" => RefundStatus.Refunded,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Bilinmeyen refund durumu."),
    };
}
