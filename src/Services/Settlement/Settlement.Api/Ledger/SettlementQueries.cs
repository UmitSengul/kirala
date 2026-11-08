using Microsoft.EntityFrameworkCore;
using Settlement.Api.Data;
using Settlement.Api.Domain;

namespace Settlement.Api.Ledger;

/// <summary>
/// AC-8 (P20-B) admin sorguları + P20-C (D-P27-2) kullanılabilir bakiye. Toplamlar <c>kind</c>'a
/// göre ayrıştırılır; net tek formülle <c>SUM(vendor_amount)</c> (D-P26-3), available ise
/// <c>net − Σ payout(requested|paid)</c> (D-P27-2).
/// </summary>
public sealed class SettlementQueries(SettlementDbContext db)
{
    public async Task<VendorSummaryResponse> GetSummaryAsync(
        Guid vendorId,
        CancellationToken cancellationToken)
    {
        var rows = await db.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.VendorId == vendorId)
            .GroupBy(entry => entry.Currency)
            .Select(group => new
            {
                Currency = group.Key,
                GrossSales = group
                    .Where(entry => entry.Kind == LedgerKinds.Sale)
                    .Sum(entry => entry.Gross),
                Refunds = -group
                    .Where(entry => entry.Kind == LedgerKinds.Refund)
                    .Sum(entry => entry.Gross),
                Commission = group
                    .Where(entry => entry.Kind == LedgerKinds.Sale)
                    .Sum(entry => entry.Commission),
                CommissionReversed = -group
                    .Where(entry => entry.Kind == LedgerKinds.Refund)
                    .Sum(entry => entry.Commission),
                NetEarnings = group.Sum(entry => entry.VendorAmount),
            })
            .ToListAsync(cancellationToken);

        // D-P27-2: requested bakiyeyi rezerve eder, paid kalıcı düşer; rejected toplama girmez.
        var reserved = await db.PayoutRequests
            .AsNoTracking()
            .Where(payout => payout.VendorId == vendorId
                && (payout.Status == PayoutStatuses.Requested || payout.Status == PayoutStatuses.Paid))
            .GroupBy(payout => payout.Currency)
            .Select(group => new { Currency = group.Key, Amount = group.Sum(payout => payout.Amount) })
            .ToListAsync(cancellationToken);

        var reservedByCurrency = reserved.ToDictionary(
            row => row.Currency,
            row => row.Amount,
            StringComparer.Ordinal);

        var currencies = rows
            .OrderBy(row => row.Currency, StringComparer.Ordinal)
            .Select(row => new CurrencySummary(
                row.Currency,
                row.GrossSales,
                row.Refunds,
                row.Commission,
                row.CommissionReversed,
                row.NetEarnings,
                row.NetEarnings - reservedByCurrency.GetValueOrDefault(row.Currency)))
            .ToList();

        return new VendorSummaryResponse(vendorId, currencies);
    }

    public async Task<LedgerPageResponse> GetLedgerAsync(
        Guid vendorId,
        int page,
        int pageSize,
        string? currency,
        CancellationToken cancellationToken)
    {
        var query = db.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.VendorId == vendorId);

        if (!string.IsNullOrWhiteSpace(currency))
        {
            query = query.Where(entry => entry.Currency == currency.Trim());
        }

        var total = await query.CountAsync(cancellationToken);
        var skip = (long)(page - 1) * pageSize;
        List<LedgerEntryDto> items;

        if (skip > int.MaxValue)
        {
            // int.MaxValue sınırı aşan sayfa boş döner; çarpım taşması 500 üretmez.
            items = [];
        }
        else
        {
            items = await query
                .OrderByDescending(entry => entry.CreatedAt)
                .ThenByDescending(entry => entry.Id)
                .Skip((int)skip)
                .Take(pageSize)
                .Select(entry => new LedgerEntryDto(
                    entry.Id,
                    entry.BookingId,
                    entry.VendorId,
                    entry.MarketId,
                    entry.Kind,
                    entry.Gross,
                    entry.Commission,
                    entry.VendorAmount,
                    entry.Currency,
                    entry.CommissionRate,
                    entry.OccurredAt,
                    entry.SourceEventId,
                    entry.CreatedAt))
                .ToListAsync(cancellationToken);
        }

        return new LedgerPageResponse(vendorId, page, pageSize, total, items);
    }

    public async Task<BookingLedgerResponse?> GetBookingAsync(
        Guid bookingId,
        CancellationToken cancellationToken)
    {
        var booking = await db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.BookingId == bookingId, cancellationToken);

        if (booking is null)
        {
            return null;
        }

        var entries = await db.LedgerEntries
            .AsNoTracking()
            .Where(entry => entry.BookingId == bookingId)
            .OrderBy(entry => entry.CreatedAt)
            .ThenBy(entry => entry.Id)
            .Select(entry => new LedgerEntryDto(
                entry.Id,
                entry.BookingId,
                entry.VendorId,
                entry.MarketId,
                entry.Kind,
                entry.Gross,
                entry.Commission,
                entry.VendorAmount,
                entry.Currency,
                entry.CommissionRate,
                entry.OccurredAt,
                entry.SourceEventId,
                entry.CreatedAt))
            .ToListAsync(cancellationToken);

        return new BookingLedgerResponse(
            new BookingDto(
                booking.BookingId,
                booking.VendorId,
                booking.MarketId,
                booking.ItemId,
                booking.Currency,
                booking.Gross,
                booking.CommissionRate,
                booking.ConfirmedAt),
            entries);
    }
}

/// <summary>
/// AC-2: para birimi başına toplamlar. <c>AvailableAmount</c> P20-C ile eklenen alandır
/// (<c>netEarnings − requested|paid payout</c>); diğer alanlar P20-B anlamını korur.
/// </summary>
public sealed record CurrencySummary(
    string Currency,
    decimal GrossSales,
    decimal Refunds,
    decimal Commission,
    decimal CommissionReversed,
    decimal NetEarnings,
    decimal AvailableAmount);

public sealed record VendorSummaryResponse(Guid VendorId, IReadOnlyList<CurrencySummary> Currencies);

public sealed record LedgerEntryDto(
    Guid Id,
    Guid BookingId,
    Guid VendorId,
    string MarketId,
    string Kind,
    decimal Gross,
    decimal Commission,
    decimal VendorAmount,
    string Currency,
    decimal CommissionRate,
    DateTimeOffset OccurredAt,
    Guid SourceEventId,
    DateTimeOffset CreatedAt);

public sealed record LedgerPageResponse(
    Guid VendorId,
    int Page,
    int PageSize,
    int Total,
    IReadOnlyList<LedgerEntryDto> Items);

public sealed record BookingDto(
    Guid BookingId,
    Guid VendorId,
    string MarketId,
    Guid ItemId,
    string Currency,
    decimal Gross,
    decimal CommissionRate,
    DateTimeOffset ConfirmedAt);

public sealed record BookingLedgerResponse(BookingDto Booking, IReadOnlyList<LedgerEntryDto> Entries);
