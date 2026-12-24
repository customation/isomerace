using System.Collections;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace IsomerAce.Data;

/// <summary>
/// Runs SQL on a connection and maps the result, in one call.
/// </summary>
/// <remarks>
/// <para>
/// <c>param</c> supplies the command's parameters: an object (often an
/// anonymous one) whose public properties and fields become parameters of the
/// same names, or a dictionary of names to values. A collection member is
/// expanded for use with <c>in</c>: <c>where Id in @ids</c>.
/// </para>
/// <para>
/// A connection that is closed is opened for the call and closed after it.
/// Rows map to <c>T</c> as <see cref="Mapper{TTarget}"/> describes. For
/// parameters that need a type, a size or a direction, pass a <see cref="QueryParameters"/>.
/// </para>
/// <para>
/// Where <c>T</c> collects from the rows (a join into orders that each hold
/// their lines, see <see cref="Mapper{TTarget}"/>), "row" below reads
/// "object": all the objects, the first object with everything it holds, the
/// only object. An unbuffered query folds the rows as they come.
/// </para>
/// </remarks>
public static partial class DbConnectionExtensions
{
    /// <summary>Runs a query and returns all its rows.</summary>
    public static List<T> Query<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
    {
        bool close = Open(connection);
        try
        {
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            using DbDataReader reader = Read(command, CommandBehavior.SingleResult);
            return RowMappers<T>.MapAll(reader);
        }
        finally
        {
            Close(connection, close);
        }
    }

    /// <summary>Runs a query and returns all its rows.</summary>
    public static async Task<List<T>> QueryAsync<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
#if !NETSTANDARD2_0
            await
#endif
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
#if !NETSTANDARD2_0
            await
#endif
            using DbDataReader reader = await ReadAsync(command, CommandBehavior.SingleResult, cancellationToken)
                .ConfigureAwait(false);
            return await RowMappers<T>.MapAllAsync(reader, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs a query and hands out its rows one at a time, as they are read.
    /// The connection is in use until the enumeration ends or is disposed.
    /// </summary>
    /// <remarks>
    /// Where <typeparamref name="T"/> is collected from several rows (see
    /// <see cref="Mapper{TTarget}"/>), the rows are folded as they come. An object
    /// is handed out when the rows of the next object begin, and the last one
    /// when the rows end, so memory does not grow with the result: the object
    /// being made and the one last handed out are held, and one key per
    /// object handed out, so that none is handed out twice. The rows of one
    /// object must come together, in any order among themselves; the objects
    /// need not be in order of their keys. <c>Query</c> takes rows in any order.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The rows of an object do not come together: its key came again after the object was handed out.
    /// Thrown from the enumeration at that row, after the objects before it.
    /// </exception>
    public static IEnumerable<T> QueryUnbuffered<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
    {
        bool close = Open(connection);
        try
        {
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            using DbDataReader reader = Read(command, CommandBehavior.SingleResult);

            foreach (T item in Mapper<T>.Stream(reader))
            {
                yield return item;
            }
        }
        finally
        {
            Close(connection, close);
        }
    }

    /// <summary>
    /// Runs a query and hands out its rows one at a time, as they are read.
    /// The connection is in use until the enumeration ends or is disposed.
    /// </summary>
    /// <remarks>
    /// Where <typeparamref name="T"/> is collected from several rows (see
    /// <see cref="Mapper{TTarget}"/>), the rows are folded as they come. An object
    /// is handed out when the rows of the next object begin, and the last one
    /// when the rows end, so memory does not grow with the result: the object
    /// being made and the one last handed out are held, and one key per
    /// object handed out, so that none is handed out twice. The rows of one
    /// object must come together, in any order among themselves; the objects
    /// need not be in order of their keys. <c>Query</c> takes rows in any order.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The rows of an object do not come together: its key came again after the object was handed out.
    /// Thrown from the enumeration at that row, after the objects before it.
    /// </exception>
    public static async IAsyncEnumerable<T> QueryUnbufferedAsync<T>(this DbConnection connection, string sql,
        object? param = null, DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
#if !NETSTANDARD2_0
            await
#endif
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
#if !NETSTANDARD2_0
            await
#endif
            using DbDataReader reader = await ReadAsync(command, CommandBehavior.SingleResult, cancellationToken)
                .ConfigureAwait(false);

            await foreach (T item in Mapper<T>.StreamAsync(reader, cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>Returns the first row. Throws when there is none.</summary>
    public static T QueryFirst<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
        => QueryRow<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.First);

    /// <summary>Returns the first row, or the default of <typeparamref name="T"/> when there is none.</summary>
    public static T? QueryFirstOrDefault<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
        => QueryRow<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.FirstOrDefault);

    /// <summary>Returns the only row. Throws when there is none or more than one.</summary>
    public static T QuerySingle<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
        => QueryRow<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.Single);

    /// <summary>
    /// Returns the only row, or the default of <typeparamref name="T"/> when
    /// there is none. Throws when there is more than one.
    /// </summary>
    public static T? QuerySingleOrDefault<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
        => QueryRow<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.SingleOrDefault);

    /// <summary>Returns the first row. Throws when there is none.</summary>
    public static Task<T> QueryFirstAsync<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowAsync<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.First, cancellationToken);

    /// <summary>Returns the first row, or the default of <typeparamref name="T"/> when there is none.</summary>
    public static Task<T?> QueryFirstOrDefaultAsync<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowAsync<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.FirstOrDefault, cancellationToken)!;

    /// <summary>Returns the only row. Throws when there is none or more than one.</summary>
    public static Task<T> QuerySingleAsync<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowAsync<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.Single, cancellationToken);

    /// <summary>
    /// Returns the only row, or the default of <typeparamref name="T"/> when
    /// there is none. Throws when there is more than one.
    /// </summary>
    public static Task<T?> QuerySingleOrDefaultAsync<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
        => QueryRowAsync<T>(connection, sql, param, transaction, commandTimeout, commandType, RowCount.SingleOrDefault, cancellationToken)!;

    /// <summary>
    /// Runs a command that returns no rows, and returns the number of rows it
    /// affected. Given a collection as <paramref name="param"/>, runs the
    /// command once per element and returns the total.
    /// </summary>
    public static int Execute(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
    {
        bool close = Open(connection);
        try
        {
            if (!IsBatch(param))
            {
                using DbCommand single = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
                return single.ExecuteNonQuery();
            }

            using DbCommand command = CreateCommand(connection, sql, null, transaction, commandTimeout, commandType);
            int total = 0;

            foreach (object? one in (IEnumerable)param!)
            {
                Rebind(command, sql, one);
                total += command.ExecuteNonQuery();
            }

            return total;
        }
        finally
        {
            Close(connection, close);
        }
    }

    /// <summary>
    /// Runs a command that returns no rows, and returns the number of rows it
    /// affected. Given a collection as <paramref name="param"/>, runs the
    /// command once per element and returns the total.
    /// </summary>
    public static async Task<int> ExecuteAsync(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsBatch(param))
            {
#if !NETSTANDARD2_0
                await
#endif
                using DbCommand single = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
                return await single.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

#if !NETSTANDARD2_0
            await
#endif
            using DbCommand command = CreateCommand(connection, sql, null, transaction, commandTimeout, commandType);
            int total = 0;

            foreach (object? one in (IEnumerable)param!)
            {
                Rebind(command, sql, one);
                total += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            return total;
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the first column of the first row, or the default of
    /// <typeparamref name="T"/> when there is no row or the value is null.
    /// </summary>
    public static T? ExecuteScalar<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
    {
        bool close = Open(connection);
        try
        {
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            return Scalar<T>(command.ExecuteScalar(), command);
        }
        finally
        {
            Close(connection, close);
        }
    }

    /// <summary>
    /// Returns the first column of the first row, or the default of
    /// <typeparamref name="T"/> when there is no row or the value is null.
    /// </summary>
    public static async Task<T?> ExecuteScalarAsync<T>(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
#if !NETSTANDARD2_0
            await
#endif
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            return Scalar<T>(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), command);
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Runs a command that returns several results, to be read one after the
    /// other from the returned object. Dispose it when done.
    /// </summary>
    public static MultipleResults QueryMultiple(this DbConnection connection, string sql, object? param = null,
        DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null)
    {
        bool close = Open(connection);
        DbCommand? command = null;
        try
        {
            command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            return new MultipleResults(connection, command, Read(command, CommandBehavior.Default), close);
        }
        catch
        {
            command?.Dispose();
            Close(connection, close);
            throw;
        }
    }

    /// <summary>
    /// Runs a command that returns several results, to be read one after the
    /// other from the returned object. Dispose it when done.
    /// </summary>
    public static async Task<MultipleResults> QueryMultipleAsync(this DbConnection connection, string sql,
        object? param = null, DbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        DbCommand? command = null;
        try
        {
            command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            DbDataReader reader = await ReadAsync(command, CommandBehavior.Default, cancellationToken).ConfigureAwait(false);
            return new MultipleResults(connection, command, reader, close);
        }
        catch
        {
            if (command != null)
            {
                await command.DisposeAsync().ConfigureAwait(false);
            }

            await CloseAsync(connection, close).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Runs a query and reads its rows with the method <paramref name="rowReader"/> makes for the result.</summary>
    private static List<TResult> QueryRows<TResult>(DbConnection connection, string sql, object? param,
        DbTransaction? transaction, int? commandTimeout, CommandType? commandType,
        Func<DbDataReader, Func<DbDataReader, TResult>> rowReader)
    {
        bool close = Open(connection);
        try
        {
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            using DbDataReader reader = Read(command, CommandBehavior.SingleResult);
            Func<DbDataReader, TResult> read = rowReader(reader);
            List<TResult> list = [];

            while (reader.Read())
            {
                list.Add(read(reader));
            }

            return list;
        }
        finally
        {
            Close(connection, close);
        }
    }

    private static async Task<List<TResult>> QueryRowsAsync<TResult>(DbConnection connection, string sql, object? param,
        DbTransaction? transaction, int? commandTimeout, CommandType? commandType,
        Func<DbDataReader, Func<DbDataReader, TResult>> rowReader, CancellationToken cancellationToken)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
#if !NETSTANDARD2_0
            await
#endif
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
#if !NETSTANDARD2_0
            await
#endif
            using DbDataReader reader = await ReadAsync(command, CommandBehavior.SingleResult, cancellationToken)
                .ConfigureAwait(false);
            Func<DbDataReader, TResult> read = rowReader(reader);
            List<TResult> list = [];

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(read(reader));
            }

            return list;
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>The mapper for one of the objects in a joined row: the columns from its start to the next start.</summary>
    private static Func<DbDataReader, T> Part<T>(DbDataReader reader, int[] starts, int index)
    {
        int end = index + 1 < starts.Length ? starts[index + 1] : reader.FieldCount;
        return RowMappers<T>.For(reader, starts[index], end - starts[index]);
    }

    private enum RowCount
    {
        First,
        FirstOrDefault,
        Single,
        SingleOrDefault,
    }

    private static T QueryRow<T>(DbConnection connection, string sql, object? param, DbTransaction? transaction,
        int? commandTimeout, CommandType? commandType, RowCount rows)
    {
        bool close = Open(connection);
        try
        {
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
            using DbDataReader reader = Read(command, Behavior<T>(rows));

            if (RowMappers<T>.Folds(reader))
            {
                return OneOf(RowMappers<T>.MapAll(reader), rows);
            }

            // Before the first Read: a provider may then report types from what the row holds.
            Func<DbDataReader, T> map = RowMappers<T>.For(reader);

            if (!reader.Read())
            {
                return NoRow<T>(rows);
            }

            T row = map(reader);
            return rows >= RowCount.Single && reader.Read() ? throw MoreThanOne() : row;
        }
        finally
        {
            Close(connection, close);
        }
    }

    private static async Task<T> QueryRowAsync<T>(DbConnection connection, string sql, object? param,
        DbTransaction? transaction, int? commandTimeout, CommandType? commandType, RowCount rows,
        CancellationToken cancellationToken)
    {
        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
#if !NETSTANDARD2_0
            await
#endif
            using DbCommand command = CreateCommand(connection, sql, param, transaction, commandTimeout, commandType);
#if !NETSTANDARD2_0
            await
#endif
            using DbDataReader reader = await ReadAsync(command, Behavior<T>(rows), cancellationToken)
                .ConfigureAwait(false);

            if (RowMappers<T>.Folds(reader))
            {
                return OneOf(await RowMappers<T>.MapAllAsync(reader, cancellationToken).ConfigureAwait(false), rows);
            }

            Func<DbDataReader, T> map = RowMappers<T>.For(reader);

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return NoRow<T>(rows);
            }

            T row = map(reader);
            return rows >= RowCount.Single && await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? throw MoreThanOne()
                : row;
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// First needs one row only; Single must see whether a second one
    /// follows. One row is not enough for a <typeparamref name="T"/> that
    /// may be collected from several.
    /// </summary>
    private static CommandBehavior Behavior<T>(RowCount rows)
        => rows >= RowCount.Single || RowMappers<T>.CouldFold
            ? CommandBehavior.SingleResult
            : CommandBehavior.SingleResult | CommandBehavior.SingleRow;

    /// <summary>The first of the objects that the rows were folded into, held to the same rules as a row is.</summary>
    private static T OneOf<T>(List<T> folded, RowCount rows)
        => folded.Count == 0 ? NoRow<T>(rows)
            : rows >= RowCount.Single && folded.Count > 1 ? throw MoreThanOne()
            : folded[0];

    private static T NoRow<T>(RowCount rows)
        => rows is RowCount.FirstOrDefault or RowCount.SingleOrDefault
            ? default!
            : throw new InvalidOperationException("The query returned no rows.");

    private static InvalidOperationException MoreThanOne() => new("The query returned more than one row.");

    private static T? Scalar<T>(object? value, DbCommand command)
        => value is null or DBNull ? default : Conversions.Unbox<T>(MySqlRules.Value<T>(value, command));

    /// <summary>Runs a command whose rows are to be mapped.</summary>
    private static DbDataReader Read(DbCommand command, CommandBehavior behavior)
        => MySqlRules.Reader(command.ExecuteReader(behavior), command);

    /// <summary>As <see cref="Read"/>, without blocking.</summary>
    private static async Task<DbDataReader> ReadAsync(DbCommand command, CommandBehavior behavior, CancellationToken cancellationToken)
        => MySqlRules.Reader(await command.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false), command);

    /// <summary>
    /// Where each of <paramref name="count"/> objects starts in a row: the
    /// first at column 0, each next one at the next column named by <paramref name="splitOn"/>.
    /// </summary>
    private static int[] SplitPoints(DbDataReader reader, string splitOn, int count)
    {
#if NETSTANDARD2_0
        string[] names = splitOn.Split(',').Select(name => name.Trim()).Where(name => name.Length > 0).ToArray();
#else
        string[] names = splitOn.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
#endif
        if (names.Length == 0)
        {
            throw new ArgumentException("splitOn names no column.", nameof(splitOn));
        }

        int[] starts = new int[count];

        for (int i = 1; i < count; i++)
        {
            string name = names[Math.Min(i - 1, names.Length - 1)];
            int ordinal = starts[i - 1] + 1;

            while (ordinal < reader.FieldCount && !string.Equals(reader.GetName(ordinal), name, StringComparison.OrdinalIgnoreCase))
            {
                ordinal++;
            }

            if (ordinal >= reader.FieldCount)
            {
                throw new ArgumentException(
                    $"The result has no column '{name}' after column {starts[i - 1]} to split on.", nameof(splitOn));
            }

            starts[i] = ordinal;
        }

        return starts;
    }

    /// <summary>
    /// Whether <paramref name="param"/> is a collection of parameter objects,
    /// one per execution, and not a single set of parameters.
    /// </summary>
    private static bool IsBatch(object? param)
        => param is IEnumerable and not string and not IEnumerable<KeyValuePair<string, object?>>;

    private static void Rebind(DbCommand command, string sql, object? param)
    {
        // The text too: expanding a collection parameter rewrites it.
        command.Parameters.Clear();
        command.CommandText = sql;

        if (param != null)
        {
            ParameterBinder.Bind(command, param);
        }
    }

    private static DbCommand CreateCommand(DbConnection connection, string sql, object? param,
        DbTransaction? transaction, int? commandTimeout, CommandType? commandType)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText = sql;

        if (transaction != null)
        {
            command.Transaction = transaction;
        }

        if (commandTimeout is int seconds)
        {
            command.CommandTimeout = seconds;
        }

        if (commandType is CommandType type)
        {
            command.CommandType = type;
        }

        if (param != null)
        {
            ParameterBinder.Bind(command, param);
        }

        return command;
    }

    /// <summary>Opens a closed connection. Returns whether it did, so the caller closes it again.</summary>
    private static bool Open(DbConnection connection)
    {
        if (connection.State != ConnectionState.Closed)
        {
            return false;
        }

        connection.Open();
        return true;
    }

    private static async ValueTask<bool> OpenAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (connection.State != ConnectionState.Closed)
        {
            return false;
        }

        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    internal static void Close(DbConnection connection, bool close)
    {
        if (close)
        {
            connection.Close();
        }
    }

    internal static ValueTask CloseAsync(DbConnection connection, bool close)
        => close ? new ValueTask(connection.CloseAsync()) : ValueTask.CompletedTask;
}

/// <summary>
/// The results of a command that returns several, read in order.
/// </summary>
public sealed class MultipleResults : IDisposable, IAsyncDisposable
{
    private readonly DbConnection _connection;
    private readonly DbCommand _command;
    private readonly DbDataReader _reader;
    private readonly bool _close;
    private bool _exhausted;

    internal MultipleResults(DbConnection connection, DbCommand command, DbDataReader reader, bool close)
    {
        _connection = connection;
        _command = command;
        _reader = reader;
        _close = close;
    }

    /// <summary>Reads all rows of the next result.</summary>
    public List<T> Read<T>()
    {
        CheckMore();
        List<T> rows = RowMappers<T>.MapAll(_reader);
        _exhausted = !_reader.NextResult();
        return rows;
    }

    /// <summary>Reads all rows of the next result.</summary>
    public async Task<List<T>> ReadAsync<T>(CancellationToken cancellationToken = default)
    {
        CheckMore();
        List<T> rows = await RowMappers<T>.MapAllAsync(_reader, cancellationToken).ConfigureAwait(false);
        _exhausted = !await _reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
        return rows;
    }

    /// <summary>
    /// Reads the next result and returns its first row, or the default of
    /// <typeparamref name="T"/> when it has none.
    /// </summary>
    public T? ReadFirstOrDefault<T>()
    {
        CheckMore();
        T? row;

        if (RowMappers<T>.Folds(_reader))
        {
            List<T> folded = RowMappers<T>.MapAll(_reader);
            row = folded.Count > 0 ? folded[0] : default;
        }
        else
        {
            Func<DbDataReader, T> map = RowMappers<T>.For(_reader);
            row = _reader.Read() ? map(_reader) : default;
        }

        _exhausted = !_reader.NextResult();
        return row;
    }

    private void CheckMore()
    {
        if (_exhausted)
        {
            throw new InvalidOperationException("The command returned no more results.");
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _reader.Dispose();
        _command.Dispose();
        DbConnectionExtensions.Close(_connection, _close);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _reader.DisposeAsync().ConfigureAwait(false);
        await _command.DisposeAsync().ConfigureAwait(false);
        await DbConnectionExtensions.CloseAsync(_connection, _close).ConfigureAwait(false);
    }
}
