namespace Catalog.Api.Items;

/// <summary>In-memory seed data for the P1 catalog slice (persistence comes later).</summary>
public static class ItemsStore
{
    public sealed record SeededItem(string Market, ItemDto Item);

    public static IReadOnlyList<SeededItem> All { get; } = new List<SeededItem>
    {
        Seed("DE", "11111111-1111-1111-1111-111111111101", "Kamera", 45.00m, "EUR"),
        Seed("DE", "11111111-1111-1111-1111-111111111102", "Çadır", 18.00m, "EUR"),
        Seed("DE", "11111111-1111-1111-1111-111111111103", "Drone", 90.00m, "EUR"),

        Seed("US", "22222222-2222-2222-2222-222222222201", "Camera", 50.00m, "USD"),
        Seed("US", "22222222-2222-2222-2222-222222222202", "Tent", 20.00m, "USD"),

        Seed("TR", "33333333-3333-3333-3333-333333333301", "Kamera", 1500.00m, "TRY"),
        Seed("TR", "33333333-3333-3333-3333-333333333302", "Çadır", 600.00m, "TRY"),

        Seed("RU", "44444444-4444-4444-4444-444444444401", "Камера", 4500.00m, "RUB"),
        Seed("RU", "44444444-4444-4444-4444-444444444402", "Палатка", 1800.00m, "RUB"),
    };

    public static IEnumerable<ItemDto> ForMarket(string market) =>
        All.Where(seeded => seeded.Market == market).Select(seeded => seeded.Item);

    private static SeededItem Seed(string market, string id, string title, decimal amount, string currency) =>
        new(market, new ItemDto(Guid.Parse(id), title, new MoneyDto(amount, currency)));
}
