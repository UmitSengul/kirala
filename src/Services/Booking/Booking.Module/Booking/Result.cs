namespace Booking.Api.Booking;

/// <summary>Başarılı değer ya da makine okunur hata kodu taşıyan sonuç (Availability deseni).</summary>
public readonly record struct Result<T>(T? Value, string? Error)
{
    public bool IsSuccess => Error is null;

    public static Result<T> Success(T value) => new(value, null);

    public static Result<T> Failure(string error) => new(default, error);
}
