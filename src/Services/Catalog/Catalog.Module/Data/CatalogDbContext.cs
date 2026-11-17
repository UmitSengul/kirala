using Catalog.Api.Items;
using Catalog.Api.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Data;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Item> Items => Set<Item>();

    public DbSet<CatalogOutboxMessage> OutboxMessages => Set<CatalogOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var item = modelBuilder.Entity<Item>();

        item.ToTable("items", table =>
        {
            table.HasCheckConstraint("ck_items_market", "market IN ('US','DE','TR','RU')");
            table.HasCheckConstraint("ck_items_currency", "currency IN ('USD','EUR','TRY','RUB')");
            table.HasCheckConstraint("ck_items_amount", "amount >= 0");
        });

        item.HasKey(i => i.Id);
        item.Property(i => i.Id).HasColumnName("id").ValueGeneratedNever();
        item.Property(i => i.Market).HasColumnName("market").HasMaxLength(2).IsRequired();
        item.Property(i => i.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        item.Property(i => i.VendorId).HasColumnName("vendor_id").IsRequired();
        item.Property(i => i.Amount).HasColumnName("amount").HasPrecision(18, 2);
        item.Property(i => i.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        item.Property(i => i.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        item.Property(i => i.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        // P20-A (D-P25-3): yumuşak silme; null = aktif. Index gerekmiyor (pazarlı okumalar mevcut
        // (market, id) index'ini kullanır, tablo küçük).
        item.Property(i => i.DeletedAt).HasColumnName("deleted_at").HasColumnType("timestamptz");
        item.Property(i => i.ImageUrl).HasColumnName("image_url").HasMaxLength(300);

        // Sayfalama her zaman (market, id) üzerinden okur.
        item.HasIndex(i => new { i.Market, i.Id }).HasDatabaseName("ix_items_market_id");

        item.HasData(CatalogSeed.Items);

        ConfigureOutbox(modelBuilder);
    }

    private static void ConfigureOutbox(ModelBuilder modelBuilder)
    {
        var outbox = modelBuilder.Entity<CatalogOutboxMessage>();

        // Booking/Payment ile aynı şema (P4-A): eventId = id, payload jsonb.
        outbox.ToTable("outbox");
        outbox.HasKey(entity => entity.Id);
        outbox.Property(entity => entity.Id).HasColumnName("id").ValueGeneratedNever();
        outbox.Property(entity => entity.Type).HasColumnName("type").HasColumnType("text").IsRequired();
        outbox.Property(entity => entity.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
        outbox.Property(entity => entity.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz");
        outbox.Property(entity => entity.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        outbox.Property(entity => entity.Attempts).HasColumnName("attempts").HasDefaultValue(0);
    }
}
