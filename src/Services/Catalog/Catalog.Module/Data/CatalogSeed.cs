using System.Security.Cryptography;
using System.Text;
using Catalog.Api.Items;
using Catalog.Api.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Catalog.Api.Data;

/// <summary>
/// P1 tohum verisi. Kimlikler sabittir: testler ve yerel ortam aynı veriyi görür.
/// Her pazarda 9 ürün: sayfalama (6 + 3) gerçek veriyle gösterilebilsin.
/// </summary>
public static class CatalogSeed
{
    public static readonly DateTimeOffset SeededAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // P3-C: pazar başına tek demo satıcı. Gerçek satıcı yönetimi kapsam dışı; GUID'ler sabittir
    // ki testler, yerel ortam ve booking-confirmed.v1 olayı aynı satıcıyı görsün.
    private static readonly Guid DeVendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid UsVendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid TrVendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003");
    private static readonly Guid RuVendorId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000004");

    internal static Guid VendorIdFor(string market) => market switch
    {
        "DE" => DeVendorId,
        "US" => UsVendorId,
        "TR" => TrVendorId,
        "RU" => RuVendorId,
        _ => throw new ArgumentOutOfRangeException(nameof(market), market, "Bilinmeyen pazar."),
    };

    public static readonly Item[] Items =
    [
        Item("11111111-1111-1111-1111-111111111101", "DE", "Kamera", 45.00m, "EUR", "/items/de-camera.jpg"),
        Item("11111111-1111-1111-1111-111111111102", "DE", "Çadır", 18.00m, "EUR", "/items/de-tent.jpg"),
        Item("11111111-1111-1111-1111-111111111103", "DE", "Drone", 90.00m, "EUR", "/items/de-drone.jpg"),
        Item("11111111-1111-1111-1111-111111111104", "DE", "Beamer", 35.00m, "EUR", "/items/de-drone.jpg"),
        Item("11111111-1111-1111-1111-111111111105", "DE", "Kajak", 27.00m, "EUR", "/items/de-tent.jpg"),
        Item("11111111-1111-1111-1111-111111111106", "DE", "Fahrrad", 24.00m, "EUR", "/items/de-camera.jpg"),
        Item("11111111-1111-1111-1111-111111111107", "DE", "Grill", 15.00m, "EUR", "/items/de-tent.jpg"),
        Item("11111111-1111-1111-1111-111111111108", "DE", "Lautsprecher", 9.00m, "EUR", "/items/de-drone.jpg"),
        Item("11111111-1111-1111-1111-111111111109", "DE", "Schlafsack", 7.00m, "EUR", "/items/de-camera.jpg"),

        Item("22222222-2222-2222-2222-222222222201", "US", "Camera", 50.00m, "USD", "/items/us-camera.jpg"),
        Item("22222222-2222-2222-2222-222222222202", "US", "Tent", 20.00m, "USD", "/items/us-tent.jpg"),
        Item("22222222-2222-2222-2222-222222222203", "US", "Drone", 95.00m, "USD", "/items/us-camera.jpg"),
        Item("22222222-2222-2222-2222-222222222204", "US", "Tripod", 14.00m, "USD", "/items/us-tent.jpg"),
        Item("22222222-2222-2222-2222-222222222205", "US", "Projector", 38.00m, "USD", "/items/us-camera.jpg"),
        Item("22222222-2222-2222-2222-222222222206", "US", "Kayak", 30.00m, "USD", "/items/us-tent.jpg"),
        Item("22222222-2222-2222-2222-222222222207", "US", "Bike", 26.00m, "USD", "/items/us-camera.jpg"),
        Item("22222222-2222-2222-2222-222222222208", "US", "Grill", 16.00m, "USD", "/items/us-tent.jpg"),
        Item("22222222-2222-2222-2222-222222222209", "US", "Speaker", 11.00m, "USD", "/items/us-camera.jpg"),

        Item("33333333-3333-3333-3333-333333333301", "TR", "Kamera", 1500.00m, "TRY", "/items/tr-camera.jpg"),
        Item("33333333-3333-3333-3333-333333333302", "TR", "Çadır", 600.00m, "TRY", "/items/tr-tent.jpg"),
        Item("33333333-3333-3333-3333-333333333303", "TR", "Drone", 2800.00m, "TRY", "/items/tr-camera.jpg"),
        Item("33333333-3333-3333-3333-333333333304", "TR", "Tripod", 420.00m, "TRY", "/items/tr-tent.jpg"),
        Item("33333333-3333-3333-3333-333333333305", "TR", "Projeksiyon", 1150.00m, "TRY", "/items/tr-camera.jpg"),
        Item("33333333-3333-3333-3333-333333333306", "TR", "Kano", 900.00m, "TRY", "/items/tr-tent.jpg"),
        Item("33333333-3333-3333-3333-333333333307", "TR", "Bisiklet", 780.00m, "TRY", "/items/tr-camera.jpg"),
        Item("33333333-3333-3333-3333-333333333308", "TR", "Mangal", 350.00m, "TRY", "/items/tr-tent.jpg"),
        Item("33333333-3333-3333-3333-333333333309", "TR", "Hoparlör", 300.00m, "TRY", "/items/tr-camera.jpg"),

        Item("44444444-4444-4444-4444-444444444401", "RU", "Камера", 4500.00m, "RUB", "/items/ru-camera.jpg"),
        Item("44444444-4444-4444-4444-444444444402", "RU", "Палатка", 1800.00m, "RUB", "/items/ru-tent.jpg"),
        Item("44444444-4444-4444-4444-444444444403", "RU", "Дрон", 8500.00m, "RUB", "/items/ru-camera.jpg"),
        Item("44444444-4444-4444-4444-444444444404", "RU", "Штатив", 1300.00m, "RUB", "/items/ru-tent.jpg"),
        Item("44444444-4444-4444-4444-444444444405", "RU", "Проектор", 3400.00m, "RUB", "/items/ru-camera.jpg"),
        Item("44444444-4444-4444-4444-444444444406", "RU", "Каяк", 2700.00m, "RUB", "/items/ru-tent.jpg"),
        Item("44444444-4444-4444-4444-444444444407", "RU", "Велосипед", 2400.00m, "RUB", "/items/ru-camera.jpg"),
        Item("44444444-4444-4444-4444-444444444408", "RU", "Гриль", 1100.00m, "RUB", "/items/ru-tent.jpg"),
        Item("44444444-4444-4444-4444-444444444409", "RU", "Колонка", 950.00m, "RUB", "/items/ru-camera.jpg"),
    ];

    private static Item Item(
        string id,
        string market,
        string title,
        decimal amount,
        string currency,
        string imageUrl) =>
        new()
        {
            Id = Guid.Parse(id),
            Market = market,
            Title = title,
            VendorId = VendorIdFor(market),
            Amount = amount,
            Currency = currency,
            CreatedAt = SeededAt,
            UpdatedAt = SeededAt,
            ImageUrl = imageUrl,
        };

    /// <summary>
    /// D-P4-3: seed ürünleri eksikse ekler ve her ürün için <c>item.upserted</c> olayını
    /// <b>aynı</b> <see cref="DbContext.SaveChangesAsync(CancellationToken)"/> içinde outbox'a yazar.
    /// Idempotenttir: deterministik <c>eventId</c> sayesinde ikinci çalıştırma yeni olay üretmez.
    /// </summary>
    /// <returns>Yazılan olay sayısı.</returns>
    public static async Task<int> SeedAsync(
        CatalogDbContext db,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        // Olayın üretim anı ile ürünün değişiklik anı ayrıdır (D-P4-2): occurredAt = now,
        // payload.updatedAt = ürünün kaynak sistemdeki son değişikliği (seed'de SeededAt).
        var occurredAt = timeProvider.GetUtcNow();
        var seedIds = Items.Select(item => item.Id).ToArray();
        var existingItems = await db.Items
            .Where(item => seedIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var seedEventIds = Items.ToDictionary(item => item.Id, item => SeedEventId(item.Id));
        var eventIds = seedEventIds.Values.ToArray();
        var existingEventIds = await db.OutboxMessages
            .Where(message => eventIds.Contains(message.Id))
            .Select(message => message.Id)
            .ToListAsync(cancellationToken);
        var existingEvents = existingEventIds.ToHashSet();

        var events = new List<CatalogOutboxMessage>();

        foreach (var seed in Items)
        {
            Item item;
            if (existingItems.TryGetValue(seed.Id, out var stored))
            {
                item = stored;
            }
            else
            {
                item = seed;
                db.Items.Add(seed);
            }

            var eventId = seedEventIds[seed.Id];
            if (existingEvents.Contains(eventId))
            {
                continue;
            }

            var envelope = ItemUpsertedEvent.Create(eventId, item, traceId: "seed", occurredAt);
            events.Add(new CatalogOutboxMessage
            {
                Id = eventId,
                Type = ItemUpsertedEvent.Type,
                Payload = ItemUpsertedEvent.Serialize(envelope),
                OccurredAt = occurredAt,
                Attempts = 0,
            });
        }

        if (events.Count > 0)
        {
            db.OutboxMessages.AddRange(events);
        }

        // Ürünler ve olaylar tek SaveChanges/transaction: biri yazılıp diğeri yazılmadan kalamaz (AC-1).
        await db.SaveChangesAsync(cancellationToken);
        return events.Count;
    }

    /// <summary>Seed olaylarının deterministik kimliği; seed'in idempotent kalmasını sağlar.</summary>
    public static Guid SeedEventId(Guid itemId)
    {
        var hash = SHA256.HashData(
            Encoding.UTF8.GetBytes($"kirala.catalog.item.upserted.v1:{itemId:N}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}
