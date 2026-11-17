using System.Globalization;

namespace Payment.Api.Payments;

/// <summary>
/// D-P5-9 para doğrulaması: <c>0.01 ≤ amount ≤ 9.999.999,99</c>, en çok 2 ondalık,
/// desteklenen para birimleri <c>USD|EUR|TRY|RUB</c>. <c>double</c>/<c>float</c> yok.
/// </summary>
public readonly record struct Money(decimal Amount, string Currency)
{
    public const decimal Minimum = 0.01m;
    public const decimal Maximum = 9_999_999.99m;

    private static readonly string[] SupportedCurrencies = ["USD", "EUR", "TRY", "RUB"];

    public static Result<Money> Create(decimal amount, string? currency)
    {
        if (amount < Minimum || amount > Maximum || decimal.Round(amount, 2, MidpointRounding.ToZero) != amount)
        {
            return Result<Money>.Failure(PaymentErrors.AmountInvalid);
        }

        var normalized = NormalizeCurrency(currency);

        return SupportedCurrencies.Contains(normalized, StringComparer.Ordinal)
            ? Result<Money>.Success(new Money(amount, normalized))
            : Result<Money>.Failure(PaymentErrors.CurrencyUnsupported);
    }

    public static string NormalizeCurrency(string? currency)
        => (currency ?? string.Empty).Trim().ToUpperInvariant();

    public string ToCanonicalAmount() => Amount.ToString("0.00", CultureInfo.InvariantCulture);
}
