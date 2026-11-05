using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Catalog.Tests.Infrastructure;

/// <summary>
/// AC-1: outbox INSERT'ini patlatır. Seed ürünleri ve olayları tek SaveChanges/transaction
/// içinde yazıyorsa ürünler de geri alınır; ayrı yazılıyorsa ürünler kalır (mutasyon kanıtı).
/// </summary>
public sealed class CatalogOutboxInsertFailingInterceptor : DbCommandInterceptor
{
    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        ThrowIfOutboxInsert(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfOutboxInsert(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        ThrowIfOutboxInsert(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfOutboxInsert(command);
        return ValueTask.FromResult(result);
    }

    private static void ThrowIfOutboxInsert(DbCommand command)
    {
        if (command.CommandText.Contains("outbox", StringComparison.OrdinalIgnoreCase)
            && command.CommandText.Contains("INSERT", StringComparison.OrdinalIgnoreCase))
        {
            throw new CatalogOutboxInsertFailingException();
        }
    }
}

public sealed class CatalogOutboxInsertFailingException()
    : Exception("outbox INSERT engellendi (test)");
