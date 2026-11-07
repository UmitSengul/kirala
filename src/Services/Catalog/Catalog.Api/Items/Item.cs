namespace Catalog.Api.Items;

/// <summary>Katalog ürünü. Para tek bir para biriminde saklanır; dönüşüm yapılmaz.</summary>
public sealed class Item
{
    public required Guid Id { get; init; }

    /// <summary>Pazar kodu: US, DE, TR, RU.</summary>
    public required string Market { get; init; }

    public required string Title { get; set; }

    /// <summary>
    /// Ürünün satıcısı. P3-C'de pazar başına tek demo satıcı; gerçek satıcı yönetimi kapsam dışı.
    /// <c>booking-confirmed.v1</c> olayı bu alanı zorunlu kılar.
    /// </summary>
    public required Guid VendorId { get; init; }

    /// <summary>Kuruşsuz ondalık; <c>numeric(18,2)</c>.</summary>
    public required decimal Amount { get; set; }

    /// <summary>ISO 4217; pazarın para birimi.</summary>
    public required string Currency { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Ürünün son değişiklik zamanı (D-P4-2). <c>item.upserted</c> olayı bunu taşır; tüketici
    /// daha eski olayı yok sayar. Seed'de <c>created_at</c> ile aynı değerdir.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// P20-A (D-P25-3): yumuşak silme zamanı. <c>null</c> = aktif ürün. Satır silinmez; geçmiş
    /// rezervasyonların <c>itemId</c> atfı korunur. Public ve vendor okumaları bunu süzer.
    /// </summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Kart görseli. Şimdilik web uygulamasındaki statik yol (<c>/items/...</c>);
    /// ürün fotoğrafları MinIO'ya taşındığında mutlak adres olacak.
    /// </summary>
    public string? ImageUrl { get; set; }
}
