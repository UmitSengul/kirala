namespace Settlement.Api.Domain;

/// <summary>D-P26-3: defter satırı türleri. Değerler veritabanında metin olarak saklanır.</summary>
public static class LedgerKinds
{
    public const string Sale = "sale";
    public const string Refund = "refund";
}

/// <summary>Desteklenen para birimleri (olay sözleşmeleriyle aynı; dönüşüm yok).</summary>
public static class SettlementValues
{
    public static readonly string[] Currencies = ["USD", "EUR", "TRY", "RUB"];

    public static bool IsSupportedCurrency(string? currency)
        => !string.IsNullOrWhiteSpace(currency)
            && Currencies.Contains(currency, StringComparer.Ordinal);
}
