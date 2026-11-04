using Catalog.Api.Items;

namespace Catalog.Api.Data;

/// <summary>
/// P1 tohum verisi. Kimlikler sabittir: testler ve yerel ortam aynı veriyi görür.
/// </summary>
internal static class CatalogSeed
{
    private static readonly DateTimeOffset SeededAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static readonly Item[] Items =
    [
        Item("11111111-1111-1111-1111-111111111101", "DE", "Kamera", 45.00m, "EUR", "/items/de-camera.jpg"),
        Item("11111111-1111-1111-1111-111111111102", "DE", "Çadır", 18.00m, "EUR", "/items/de-tent.jpg"),
        Item("11111111-1111-1111-1111-111111111103", "DE", "Drone", 90.00m, "EUR", "/items/de-drone.jpg"),

        Item("22222222-2222-2222-2222-222222222201", "US", "Camera", 50.00m, "USD", "/items/us-camera.jpg"),
        Item("22222222-2222-2222-2222-222222222202", "US", "Tent", 20.00m, "USD", "/items/us-tent.jpg"),

        Item("33333333-3333-3333-3333-333333333301", "TR", "Kamera", 1500.00m, "TRY", "/items/tr-camera.jpg"),
        Item("33333333-3333-3333-3333-333333333302", "TR", "Çadır", 600.00m, "TRY", "/items/tr-tent.jpg"),

        Item("44444444-4444-4444-4444-444444444401", "RU", "Камера", 4500.00m, "RUB", "/items/ru-camera.jpg"),
        Item("44444444-4444-4444-4444-444444444402", "RU", "Палатка", 1800.00m, "RUB", "/items/ru-tent.jpg"),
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
            Amount = amount,
            Currency = currency,
            CreatedAt = SeededAt,
            ImageUrl = imageUrl,
        };
}
