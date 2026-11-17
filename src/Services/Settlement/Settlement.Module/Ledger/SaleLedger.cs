using Kirala.Messaging.Consumer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Settlement.Api.Configuration;
using Settlement.Api.Data;
using Settlement.Api.Domain;
using Settlement.Api.Events;

namespace Settlement.Api.Ledger;

/// <summary>
/// AC-1/AC-5/AC-6: <c>booking.confirmed</c> → tek <c>sale</c> satırı. Oran satış anında
/// <c>bookings.commission_rate</c> alanına snapshot'lanır (D-P26-4). İnbox + unique
/// <c>source_event_id</c> aynı transaction'da yazılır; yarışta kaybeden taraf duplicate döner.
/// </summary>
public sealed class SaleLedger(
    SettlementDbContext db,
    IOptions<SettlementOptions> options,
    TimeProvider timeProvider)
{
    public async Task<ConsumerHandlingResult> RecordAsync(
        BookingConfirmedEnvelope envelope,
        CancellationToken cancellationToken)
    {
        if (await db.ProcessedEvents
            .AsNoTracking()
            .AnyAsync(processed => processed.EventId == envelope.EventId, cancellationToken))
        {
            return ConsumerHandlingResult.Duplicate;
        }

        var payload = envelope.Payload!;
        var existing = await db.Bookings
            .AsNoTracking()
            .SingleOrDefaultAsync(booking => booking.BookingId == payload.BookingId, cancellationToken);

        decimal rate;
        var now = timeProvider.GetUtcNow();

        if (existing is null)
        {
            rate = options.Value.GetCommissionRate(payload.MarketId);

            db.Bookings.Add(new BookingRecord
            {
                BookingId = payload.BookingId,
                VendorId = payload.VendorId,
                MarketId = payload.MarketId!,
                ItemId = payload.ItemId,
                Currency = payload.Total!.Currency,
                Gross = payload.Total.Amount,
                CommissionRate = rate,
                ConfirmedAt = envelope.OccurredAt,
                CreatedAt = now,
            });
        }
        else
        {
            // Aynı booking için farklı eventId ile ikinci satış gerçek bir iş hatasıdır; sessizce
            // yutulmaz. Defter satırı yine yazılır (D-P26-6 sınır davranışı), snapshot korunur.
            if (existing.VendorId != payload.VendorId
                || !string.Equals(existing.Currency, payload.Total!.Currency, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"settlement.rejected booking.conflict bookingId={payload.BookingId}.");
            }

            rate = existing.CommissionRate;
        }

        var gross = payload.Total!.Amount;
        var commission = MoneyMath.Commission(gross, rate);

        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            BookingId = payload.BookingId,
            VendorId = payload.VendorId,
            MarketId = payload.MarketId!,
            Kind = LedgerKinds.Sale,
            Gross = gross,
            Commission = commission,
            VendorAmount = MoneyMath.Net(gross, commission),
            Currency = payload.Total.Currency,
            CommissionRate = rate,
            OccurredAt = envelope.OccurredAt,
            SourceEventId = envelope.EventId,
            CreatedAt = now,
        });

        db.ProcessedEvents.Add(new ProcessedEvent
        {
            EventId = envelope.EventId,
            Type = envelope.Type ?? "booking.confirmed",
            ReceivedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            // D-P26-6: iki tüketici yarıştı; kazanan satırı yazdı. Kendi değişikliklerimiz
            // transaction ile geri alındı; inbox'ta olay varsa duplicate say.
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
