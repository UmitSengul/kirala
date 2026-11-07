using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Settlement.Api.Data;

/// <summary>Yarış kaybını duplicate sayabilmek için Postgres unique ihlalini tanır (D-P26-6).</summary>
public static class DbErrors
{
    public static bool IsUniqueViolation(DbUpdateException exception)
        => exception.InnerException is PostgresException { SqlState: "23505" };
}
