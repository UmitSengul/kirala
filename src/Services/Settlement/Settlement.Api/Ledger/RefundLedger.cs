using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Settlement.Api.Data;
using Settlement.Api.Domain;
using Settlement.Api.Events;

namespace Settlement.Api.Ledger;

/// <summary>
/// AC-3/AC-4/AC-6: <c>payment.refunded</c> → ters kayıt (negatif brüt/komisyon/net). Ters kayıt
/// oranı booking'in snapshot'ından okunur (D-P26-4); kalan komisyon kırpması yuvarlama farklarını
/// son iadede kapatır (D-P26-5).
/// </summary>
public sealed class RefundLedger(SettlementDbContext db, TimeProvider timeProvider)
{
    public async Task<ConsumerHandlingResult> RecordAsync(
        PaymentRefundedEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (await db.ProcessedEvents
            .AsNoTracking()
            .AnyAsync(processed => processed.EventId == envelope.EventId, cancellationToken))
        {
            return ConsumerHandlingResult.Duplicate;
        }

        var payload = envelope.Payload!;
        var amount = payload.Amount!;

        var booking = await db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(record => record.BookingId == payload.BookingId, cancellationToken);

        if (booking is null)
        {
            // D-P26-9: iade booking onayından sonra gelir; yine de bilinmiyorsa satır yazılmaz,
            // geçici hata olarak yeniden denenir.
            throw new InvalidOperationException(
                $"settlement.rejected booking.not_found bookingId={payload.BookingId}.");
        }

        if (!string.Equals(booking.Currency, amount.Currency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"settlement.rejected currency.mismatch bookingId={payload.BookingId} " +
                $"booking={booking.Currency} refund={amount.Currency}.");
        }

        var rate = booking.CommissionRate;

        // Satış komisyonu pozitif, önceki ters kayıtlar negatif: toplam = kalan komisyon.
        var remainingCommission = await db.LedgerEntries
            .Where(entry => entry.BookingId == booking.BookingId)
            .SumAsync(entry => entry.Commission, cancellationToken);

        if (remainingCommission < 0m)
        {
            remainingCommission = 0m;
        }

        var reversal = Math.Min(MoneyMath.Commission(amount.Amount, rate), remainingCommission);
        var now = timeProvider.GetUtcNow();

        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            BookingId = booking.BookingId,
            VendorId = booking.VendorId,
            MarketId = booking.MarketId,
            Kind = LedgerKinds.Refund,
            Gross = -amount.Amount,
            Commission = -reversal,
            VendorAmount = -(amount.Amount - reversal),
            Currency = booking.Currency,
            CommissionRate = rate,
            OccurredAt = envelope.OccurredAt,
            SourceEventId = envelope.EventId,
            CreatedAt = now,
        });

        db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = envelope.EventId,
            Type = envelope.Type ?? "payment.refunded",
            ReceivedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();

            if (await db.ProcessedEvents
                .AsNoTracking()
                .AnyAsync(processed => processed.EventId == envelope.EventId, cancellationToken))
            {
                return ConsumerHandlingResult.Duplicate;
            }

            throw;
        }

        return ConsumerHandlingResult.Processed;
    }
}
