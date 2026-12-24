using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CarPosAPI.Tests;

/// <summary>
/// Lets a whole service run its real EF queries with no database behind it: the
/// connection is never opened, and each query is answered from memory after EF has
/// translated it to SQL. A query EF cannot translate therefore throws here exactly as
/// it would in production. Asynchronous reads only, which is all the services use.
/// </summary>
internal sealed class OfflineDatabaseInterceptor : IDbConnectionInterceptor, IDbCommandInterceptor
{
    private readonly Func<string, DataTable> _answer;
    private readonly List<string> _executedSql = new List<string>();

    /// <summary>Creates the interceptor.</summary>
    /// <param name="answer">Picks the rows for a statement; columns are matched by position.</param>
    public OfflineDatabaseInterceptor(Func<string, DataTable> answer)
    {
        _answer = answer;
    }

    /// <summary>Every statement that reached the database layer, in order.</summary>
    public IReadOnlyList<string> ExecutedSql => _executedSql;

    /// <inheritdoc />
    public ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(InterceptionResult.Suppress());
    }

    /// <inheritdoc />
    public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        _executedSql.Add(command.CommandText);

        DbDataReader reader = _answer(command.CommandText).CreateDataReader();

        return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(reader));
    }
}
