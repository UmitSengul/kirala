using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Payment.Api.Data;
using Payment.Api.Payments;

namespace Payment.Tests.Infrastructure;

/// <summary>
/// AC-4 mutasyon testi: outbox insert'i patlatır. Outbox aynı transaction'da yazılıyorsa
/// durum da geri alınır; ayrı transaction'a taşınırsa durum Captured kalır (test kırmızı).
/// </summary>
public sealed class OutboxInsertFailingInterceptor : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;

        if (context is PaymentDbContext db
            && db.ChangeTracker.Entries<OutboxMessage>().Any(entry => entry.State == EntityState.Added))
        {
            throw new InvalidOperationException("outbox yazımı başarısız (test enjeksiyonu).");
        }

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
