namespace Settlement.Api.Ledger;

/// <summary>
/// AC-1/AC-3/AC-4: para yuvarlaması tek yardımcıda. <c>decimal</c> dışında kayan nokta yok;
/// komisyon <c>Round(..., 2, AwayFromZero)</c>, net = brüt − komisyon (kuruş kaybı yok).
/// </summary>
public static class MoneyMath
{
    public static decimal Commission(decimal gross, decimal rate)
        => decimal.Round(gross * rate, 2, MidpointRounding.AwayFromZero);

    public static decimal Net(decimal gross, decimal commission) => gross - commission;
}
