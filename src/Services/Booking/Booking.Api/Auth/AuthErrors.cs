namespace Booking.Api.Auth;

/// <summary>
/// D-P6-4: kimlik doğrulama hata kodları. Gövde <see cref="Booking.Problems"/> ile aynı
/// <c>application/problem+json</c> desenini kullanır; istemci metni çevirir.
/// </summary>
public static class AuthErrors
{
    /// <summary>Token yok/boş: kimlik doğrulama denenmedi.</summary>
    public const string Unauthenticated = "auth.unauthenticated";

    /// <summary>İmza, süre, issuer veya audience hatası: token doğrulanamadı.</summary>
    public const string InvalidToken = "auth.invalid_token";

    /// <summary>Token geçerli ama <c>sub</c> yok veya UUID değil.</summary>
    public const string InvalidPrincipal = "auth.invalid_principal";

    /// <summary>Geçerli token, yazma için gereken <c>customer</c> rolü yok.</summary>
    public const string Forbidden = "auth.forbidden";
}
