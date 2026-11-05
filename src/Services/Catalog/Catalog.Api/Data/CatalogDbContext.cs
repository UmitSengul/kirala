using Catalog.Api.Items;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Data;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Item> Items => Set<Item>();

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
        item.Property(i => i.ImageUrl).HasColumnName("image_url").HasMaxLength(300);

        // Sayfalama her zaman (market, id) üzerinden okur.
        item.HasIndex(i => new { i.Market, i.Id }).HasDatabaseName("ix_items_market_id");

        item.HasData(CatalogSeed.Items);
    }
}
