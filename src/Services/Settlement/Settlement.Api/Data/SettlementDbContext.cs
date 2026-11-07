using Microsoft.EntityFrameworkCore;
using Settlement.Api.Domain;

namespace Settlement.Api.Data;

/// <summary>
/// P20-B (D-P26-1): Settlement kendi Postgres veritabanına yazar; başka servisin DB'sine erişmez.
/// Şema migration ile kurulur: <c>bookings</c>, <c>ledger_entries</c>, <c>processed_events</c>.
/// </summary>
public sealed class SettlementDbContext(DbContextOptions<SettlementDbContext> options) : DbContext(options)
{
    public DbSet<BookingRecord> Bookings => Set<BookingRecord>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureBookings(modelBuilder);
        ConfigureLedgerEntries(modelBuilder);
        ConfigureProcessedEvents(modelBuilder);
    }

    private static void ConfigureBookings(ModelBuilder modelBuilder)
    {
        var booking = modelBuilder.Entity<BookingRecord>();

        booking.ToTable("bookings");
        booking.HasKey(entity => entity.BookingId);
        booking.Property(entity => entity.BookingId).HasColumnName("booking_id").ValueGeneratedNever();
        booking.Property(entity => entity.VendorId).HasColumnName("vendor_id").IsRequired();
        booking.Property(entity => entity.MarketId).HasColumnName("market_id").HasMaxLength(2).IsRequired();
        booking.Property(entity => entity.ItemId).HasColumnName("item_id").IsRequired();
        booking.Property(entity => entity.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        booking.Property(entity => entity.Gross).HasColumnName("gross").HasPrecision(18, 2);
        booking.Property(entity => entity.CommissionRate).HasColumnName("commission_rate").HasPrecision(9, 6);
        booking.Property(entity => entity.ConfirmedAt).HasColumnName("confirmed_at").HasColumnType("timestamptz");
        booking.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }

    private static void ConfigureLedgerEntries(ModelBuilder modelBuilder)
    {
        var entry = modelBuilder.Entity<LedgerEntry>();

        entry.ToTable("ledger_entries", table =>
            table.HasCheckConstraint("ck_ledger_entries_kind", "kind IN ('sale','refund')"));

        entry.HasKey(entity => entity.Id);
        entry.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        entry.Property(entity => entity.BookingId).HasColumnName("booking_id").IsRequired();
        entry.Property(entity => entity.VendorId).HasColumnName("vendor_id").IsRequired();
        entry.Property(entity => entity.MarketId).HasColumnName("market_id").HasMaxLength(2).IsRequired();
        entry.Property(entity => entity.Kind).HasColumnName("kind").HasMaxLength(16).IsRequired();
        entry.Property(entity => entity.Gross).HasColumnName("gross").HasPrecision(18, 2);
        entry.Property(entity => entity.Commission).HasColumnName("commission").HasPrecision(18, 2);
        entry.Property(entity => entity.VendorAmount).HasColumnName("vendor_amount").HasPrecision(18, 2);
        entry.Property(entity => entity.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        entry.Property(entity => entity.CommissionRate).HasColumnName("commission_rate").HasPrecision(9, 6);
        entry.Property(entity => entity.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
        entry.Property(entity => entity.SourceEventId).HasColumnName("source_event_id").IsRequired();
        entry.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");

        // D-P26-6: olay bazlı tekillik; iki tüketici yarışında biri kazanır.
        entry.HasIndex(entity => entity.SourceEventId)
            .IsUnique()
            .HasDatabaseName("ux_ledger_entries_source_event_id");
        // AC-8: satıcı + para birimi özet/sayfalama sorguları bu indeksi kullanır.
        entry.HasIndex(entity => new { entity.VendorId, entity.Currency })
            .HasDatabaseName("ix_ledger_entries_vendor_currency");
        entry.HasIndex(entity => entity.BookingId)
            .HasDatabaseName("ix_ledger_entries_booking_id");
    }

    private static void ConfigureProcessedEvents(ModelBuilder modelBuilder)
    {
        var processed = modelBuilder.Entity<ProcessedEvent>();

        processed.ToTable("processed_events");
        processed.HasKey(entity => entity.EventId);
        processed.Property(entity => entity.EventId).HasColumnName("event_id").ValueGeneratedNever();
        processed.Property(entity => entity.Type).HasColumnName("type").HasMaxLength(64).IsRequired();
        processed.Property(entity => entity.ReceivedAt).HasColumnName("received_at").HasColumnType("timestamptz");
    }
}
