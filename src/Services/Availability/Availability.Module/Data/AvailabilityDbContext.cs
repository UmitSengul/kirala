using Availability.Api.Availability;
using Microsoft.EntityFrameworkCore;

namespace Availability.Api.Data;

public sealed class AvailabilityDbContext(DbContextOptions<AvailabilityDbContext> options) : DbContext(options)
{
    public DbSet<Hold> Holds => Set<Hold>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var hold = modelBuilder.Entity<Hold>();

        hold.ToTable("holds", table =>
        {
            // F2: ters aralık DB'de reddedilir; aksi halde generated tstzrange boş aralık üretir.
            table.HasCheckConstraint("ck_holds_period", "end_at > start_at");
        });
        hold.HasKey(entity => entity.Id);

        hold.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        hold.Property(entity => entity.ItemId).HasColumnName("item_id");
        hold.Property(entity => entity.CustomerId).HasColumnName("customer_id").HasMaxLength(64).IsRequired();
        hold.Property(entity => entity.StartAt).HasColumnName("start_at").HasColumnType("timestamptz");
        hold.Property(entity => entity.EndAt).HasColumnName("end_at").HasColumnType("timestamptz");
        hold.Property(entity => entity.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz");
        hold.Property(entity => entity.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        hold.Property(entity => entity.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasConversion(
                status => status.ToString().ToLowerInvariant(),
                value => Enum.Parse<HoldStatus>(value, true))
            .IsRequired();
        hold.Property(entity => entity.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasMaxLength(128)
            .IsRequired();
        hold.Property(entity => entity.BookingId).HasColumnName("booking_id").HasMaxLength(64);
        hold.Property(entity => entity.ReservationId).HasColumnName("reservation_id");

        // NOT: "period" generated column'dır; EF eşlemez (migration'da elle eklenir).

        // Terminal kayıtlar (expired/released) aynı anahtarla yeniden kullanılabilir (D-P2-7).
        hold.HasIndex(entity => entity.IdempotencyKey)
            .IsUnique()
            .HasFilter("status IN ('held','confirmed')")
            .HasDatabaseName("ux_holds_idempotency_key");
        hold.HasIndex(entity => new { entity.ItemId, entity.Status })
            .HasDatabaseName("ix_holds_item_id_status");
        hold.HasIndex(entity => entity.ExpiresAt)
            .HasFilter("status = 'held'")
            .HasDatabaseName("ix_holds_expires_at_held");
    }
}
