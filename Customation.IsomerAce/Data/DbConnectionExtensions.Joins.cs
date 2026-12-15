using System.Data;
using System.Data.Common;

namespace Customation.IsomerAce.Data;

// Queries whose rows hold several objects side by side (joins), for two to
// seven objects. The arities differ only in their type parameters.
public static partial class DbConnectionExtensions
{
    /// <summary>
    /// Runs a query whose rows each hold two objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    public static List<TResult> Query<T1, T2, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null)
        => QueryRows(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn));

    /// <summary>
    /// Runs a query whose rows each hold two objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TResult>> QueryAsync<T1, T2, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowsAsync(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn), cancellationToken);

    private static Func<DbDataReader, TResult> Joined<T1, T2, TResult>(
        DbDataReader reader, Func<T1, T2?, TResult> map, string splitOn)
    {
        int[] starts = SplitPoints(reader, splitOn, 2);
        Func<DbDataReader, T1> read1 = Part<T1>(reader, starts, 0);
        Func<DbDataReader, T2> read2 = Part<T2>(reader, starts, 1);
        int start2 = starts[1];

        return row => map(
            read1(row),
            row.IsDBNull(start2) ? default : read2(row));
    }

    /// <summary>
    /// Runs a query whose rows each hold three objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    public static List<TResult> Query<T1, T2, T3, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null)
        => QueryRows(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn));

    /// <summary>
    /// Runs a query whose rows each hold three objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TResult>> QueryAsync<T1, T2, T3, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowsAsync(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn), cancellationToken);

    private static Func<DbDataReader, TResult> Joined<T1, T2, T3, TResult>(
        DbDataReader reader, Func<T1, T2?, T3?, TResult> map, string splitOn)
    {
        int[] starts = SplitPoints(reader, splitOn, 3);
        Func<DbDataReader, T1> read1 = Part<T1>(reader, starts, 0);
        Func<DbDataReader, T2> read2 = Part<T2>(reader, starts, 1);
        Func<DbDataReader, T3> read3 = Part<T3>(reader, starts, 2);
        int start2 = starts[1];
        int start3 = starts[2];

        return row => map(
            read1(row),
            row.IsDBNull(start2) ? default : read2(row),
            row.IsDBNull(start3) ? default : read3(row));
    }

    /// <summary>
    /// Runs a query whose rows each hold four objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    public static List<TResult> Query<T1, T2, T3, T4, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null)
        => QueryRows(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn));

    /// <summary>
    /// Runs a query whose rows each hold four objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TResult>> QueryAsync<T1, T2, T3, T4, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowsAsync(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn), cancellationToken);

    private static Func<DbDataReader, TResult> Joined<T1, T2, T3, T4, TResult>(
        DbDataReader reader, Func<T1, T2?, T3?, T4?, TResult> map, string splitOn)
    {
        int[] starts = SplitPoints(reader, splitOn, 4);
        Func<DbDataReader, T1> read1 = Part<T1>(reader, starts, 0);
        Func<DbDataReader, T2> read2 = Part<T2>(reader, starts, 1);
        Func<DbDataReader, T3> read3 = Part<T3>(reader, starts, 2);
        Func<DbDataReader, T4> read4 = Part<T4>(reader, starts, 3);
        int start2 = starts[1];
        int start3 = starts[2];
        int start4 = starts[3];

        return row => map(
            read1(row),
            row.IsDBNull(start2) ? default : read2(row),
            row.IsDBNull(start3) ? default : read3(row),
            row.IsDBNull(start4) ? default : read4(row));
    }

    /// <summary>
    /// Runs a query whose rows each hold five objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    public static List<TResult> Query<T1, T2, T3, T4, T5, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, T5?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null)
        => QueryRows(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn));

    /// <summary>
    /// Runs a query whose rows each hold five objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TResult>> QueryAsync<T1, T2, T3, T4, T5, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, T5?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowsAsync(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn), cancellationToken);

    private static Func<DbDataReader, TResult> Joined<T1, T2, T3, T4, T5, TResult>(
        DbDataReader reader, Func<T1, T2?, T3?, T4?, T5?, TResult> map, string splitOn)
    {
        int[] starts = SplitPoints(reader, splitOn, 5);
        Func<DbDataReader, T1> read1 = Part<T1>(reader, starts, 0);
        Func<DbDataReader, T2> read2 = Part<T2>(reader, starts, 1);
        Func<DbDataReader, T3> read3 = Part<T3>(reader, starts, 2);
        Func<DbDataReader, T4> read4 = Part<T4>(reader, starts, 3);
        Func<DbDataReader, T5> read5 = Part<T5>(reader, starts, 4);
        int start2 = starts[1];
        int start3 = starts[2];
        int start4 = starts[3];
        int start5 = starts[4];

        return row => map(
            read1(row),
            row.IsDBNull(start2) ? default : read2(row),
            row.IsDBNull(start3) ? default : read3(row),
            row.IsDBNull(start4) ? default : read4(row),
            row.IsDBNull(start5) ? default : read5(row));
    }

    /// <summary>
    /// Runs a query whose rows each hold six objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    public static List<TResult> Query<T1, T2, T3, T4, T5, T6, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, T5?, T6?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null)
        => QueryRows(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn));

    /// <summary>
    /// Runs a query whose rows each hold six objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TResult>> QueryAsync<T1, T2, T3, T4, T5, T6, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, T5?, T6?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowsAsync(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn), cancellationToken);

    private static Func<DbDataReader, TResult> Joined<T1, T2, T3, T4, T5, T6, TResult>(
        DbDataReader reader, Func<T1, T2?, T3?, T4?, T5?, T6?, TResult> map, string splitOn)
    {
        int[] starts = SplitPoints(reader, splitOn, 6);
        Func<DbDataReader, T1> read1 = Part<T1>(reader, starts, 0);
        Func<DbDataReader, T2> read2 = Part<T2>(reader, starts, 1);
        Func<DbDataReader, T3> read3 = Part<T3>(reader, starts, 2);
        Func<DbDataReader, T4> read4 = Part<T4>(reader, starts, 3);
        Func<DbDataReader, T5> read5 = Part<T5>(reader, starts, 4);
        Func<DbDataReader, T6> read6 = Part<T6>(reader, starts, 5);
        int start2 = starts[1];
        int start3 = starts[2];
        int start4 = starts[3];
        int start5 = starts[4];
        int start6 = starts[5];

        return row => map(
            read1(row),
            row.IsDBNull(start2) ? default : read2(row),
            row.IsDBNull(start3) ? default : read3(row),
            row.IsDBNull(start4) ? default : read4(row),
            row.IsDBNull(start5) ? default : read5(row),
            row.IsDBNull(start6) ? default : read6(row));
    }

    /// <summary>
    /// Runs a query whose rows each hold seven objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    public static List<TResult> Query<T1, T2, T3, T4, T5, T6, T7, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, T5?, T6?, T7?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null)
        => QueryRows(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn));

    /// <summary>
    /// Runs a query whose rows each hold seven objects side by side (a join),
    /// and combines the objects of each row with <paramref name="map"/>.
    /// </summary>
    /// <param name="connection">The connection to run on.</param>
    /// <param name="sql">The query.</param>
    /// <param name="map">Combines the objects of a row into the result.</param>
    /// <param name="param">The command's parameters.</param>
    /// <param name="transaction">The transaction to run in.</param>
    /// <param name="splitOn">
    /// The name of the column where each object after the first starts; several
    /// names, separated by commas, when they differ. An object whose first
    /// column is null (an outer join without a match) is null.
    /// </param>
    /// <param name="commandTimeout">Seconds before the command is abandoned.</param>
    /// <param name="commandType">How <paramref name="sql"/> is to be read.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static Task<List<TResult>> QueryAsync<T1, T2, T3, T4, T5, T6, T7, TResult>(this DbConnection connection, string sql,
        Func<T1, T2?, T3?, T4?, T5?, T6?, T7?, TResult> map, object? param = null, DbTransaction? transaction = null,
        string splitOn = "Id", int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowsAsync(connection, sql, param, transaction, commandTimeout, commandType,
            reader => Joined(reader, map, splitOn), cancellationToken);

    private static Func<DbDataReader, TResult> Joined<T1, T2, T3, T4, T5, T6, T7, TResult>(
        DbDataReader reader, Func<T1, T2?, T3?, T4?, T5?, T6?, T7?, TResult> map, string splitOn)
    {
        int[] starts = SplitPoints(reader, splitOn, 7);
        Func<DbDataReader, T1> read1 = Part<T1>(reader, starts, 0);
        Func<DbDataReader, T2> read2 = Part<T2>(reader, starts, 1);
        Func<DbDataReader, T3> read3 = Part<T3>(reader, starts, 2);
        Func<DbDataReader, T4> read4 = Part<T4>(reader, starts, 3);
        Func<DbDataReader, T5> read5 = Part<T5>(reader, starts, 4);
        Func<DbDataReader, T6> read6 = Part<T6>(reader, starts, 5);
        Func<DbDataReader, T7> read7 = Part<T7>(reader, starts, 6);
        int start2 = starts[1];
        int start3 = starts[2];
        int start4 = starts[3];
        int start5 = starts[4];
        int start6 = starts[5];
        int start7 = starts[6];

        return row => map(
            read1(row),
            row.IsDBNull(start2) ? default : read2(row),
            row.IsDBNull(start3) ? default : read3(row),
            row.IsDBNull(start4) ? default : read4(row),
            row.IsDBNull(start5) ? default : read5(row),
            row.IsDBNull(start6) ? default : read6(row),
            row.IsDBNull(start7) ? default : read7(row));
    }
}
