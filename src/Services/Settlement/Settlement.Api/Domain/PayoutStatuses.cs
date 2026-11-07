namespace Settlement.Api.Domain;

/// <summary>
/// D-P27-1/6: payout durum makinesi <c>requested → paid | rejected</c>. Başka geçiş yoktur;
/// <c>requested</c> rezerve eder, <c>rejected</c> rezervi geri bırakır, <c>paid</c> kalıcıdır.
/// </summary>
public static class PayoutStatuses
{
    public const string Requested = "requested";
    public const string Paid = "paid";
    public const string Rejected = "rejected";

    public static readonly string[] All = [Requested, Paid, Rejected];

    public static bool IsValid(string? status)
        => status is not null && All.Contains(status, StringComparer.Ordinal);
}
