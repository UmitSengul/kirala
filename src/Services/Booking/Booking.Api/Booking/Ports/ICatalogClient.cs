namespace Booking.Api.Booking.Ports;

/// <summary>Para: <c>amount</c> + <c>currency</c>; asla tek başına sayı (Kural 4).</summary>
public sealed record Money(decimal Amount, string Currency);

/// <summary>Catalog detay ucunun Booking'e gereken alanları (vendorId C paketiyle gelir).</summary>
public sealed record CatalogItem(Guid Id, string Title, Money Price, Guid VendorId);

public interface ICatalogClient
{
    /// <summary>Ürünü isteğin pazarında okur; yoksa <c>null</c> (404).</summary>
    Task<CatalogItem?> GetItemAsync(Guid itemId, string market, CancellationToken cancellationToken = default);
}

/// <summary>Catalog 5xx/timeout; Booking bunu <c>503 catalog.unavailable</c> yapar (D-P3-4).</summary>
public sealed class CatalogUnavailableException : Exception
{
    public CatalogUnavailableException(string message)
        : base(message)
    {
    }

    public CatalogUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
