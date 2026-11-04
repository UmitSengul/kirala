namespace Catalog.Api.Items;

/// <summary>Katalog ürünü. Para tek bir para biriminde saklanır; dönüşüm yapılmaz.</summary>
public sealed class Item
{
    public required Guid Id { get; init; }

    /// <summary>Pazar kodu: US, DE, TR, RU.</summary>
    public required string Market { get; init; }

    public required string Title { get; init; }

    /// <summary>Kuruşsuz ondalık; <c>numeric(18,2)</c>.</summary>
    public required decimal Amount { get; init; }

    /// <summary>ISO 4217; pazarın para birimi.</summary>
    public required string Currency { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }
}
