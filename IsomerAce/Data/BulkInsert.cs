using System.Collections;
using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Text;

namespace IsomerAce.Data;

/// <summary>A column of the destination table, as the database describes it.</summary>
/// <param name="Name">The column's name as the database reports it.</param>
/// <param name="Type">The type of its values, not nullable.</param>
/// <param name="DataTypeName">The database's name for its type.</param>
/// <param name="Generated">Whether the database fills it itself: an identity or auto-increment column.</param>
/// <param name="ReadOnly">Whether it cannot be written: computed, a row version.</param>
/// <param name="IsMySql">Whether the database is MySQL.</param>
internal sealed record TableColumn(string Name, Type Type, string DataTypeName, bool Generated, bool ReadOnly, bool IsMySql);

/// <summary>
/// Creates a writer for a column of any value type, without knowing that
/// type where it is called: <see cref="BulkColumn.Create{TResult}"/> calls
/// back with the column typed.
/// </summary>
internal interface IBulkColumnFactory<out TResult>
{
    TResult Create<T>(BulkColumn<T> column);
}

/// <summary>
/// A destination column fed from one column of the source rows. It reads
/// the source's value as the destination's type, through a mapper compiled
/// once for the source's class and columns.
/// </summary>
/// <param name="name">The destination column's name as the database reports it.</param>
/// <param name="dataTypeName">The destination column's type as the database names it.</param>
/// <param name="type">The type written, not nullable.</param>
/// <param name="sourceOrdinal">The ordinal of the source column.</param>
/// <param name="table">The table as written in SQL, for messages.</param>
/// <param name="sourceName">The source column's name, for messages.</param>
/// <param name="sourceType">The type the source reports for its column, for messages.</param>
internal abstract class BulkColumn(string name, string dataTypeName, Type type, int sourceOrdinal,
    string table, string sourceName, Type sourceType)
{
    public string Name { get; } = name;

    public string DataTypeName { get; } = dataTypeName;

    public Type Type { get; } = type;

    public int SourceOrdinal { get; } = sourceOrdinal;

    /// <summary>Whether the source's value for this column is null on the current row.</summary>
    public bool IsNull(DbDataReader source) => source.IsDBNull(SourceOrdinal);

    /// <summary>The value as an object, for writers that take objects; <see cref="DBNull.Value"/> for null.</summary>
    public abstract object Boxed(DbDataReader source);

    /// <summary>Hands this column, typed, to <paramref name="factory"/>.</summary>
    public abstract TResult Create<TResult>(IBulkColumnFactory<TResult> factory);

    /// <summary>
    /// Whether a failed read is a value that cannot be converted. Provider
    /// errors and cancellation are not: they pass through as they are.
    /// </summary>
    protected static bool IsConversionFailure(Exception exception)
        => exception is DataException or FormatException or InvalidCastException or OverflowException or ArgumentException;

    /// <summary>The error for a value that could not be converted: names both columns and the table, and says why.</summary>
    protected DataException Failed(Exception exception)
    {
        Exception cause = exception;

        while (cause.InnerException != null)
        {
            cause = cause.InnerException;
        }

        return new DataException(
            $"Column '{sourceName}' ({sourceType.Name}) could not be written to column '{Name}' ({DataTypeName}) of {table}: {cause.Message}",
            exception);
    }
}

/// <summary>A <see cref="BulkColumn"/> whose values are <typeparamref name="T"/>.</summary>
internal abstract class BulkColumn<T>(string name, string dataTypeName, int sourceOrdinal,
    string table, string sourceName, Type sourceType)
    : BulkColumn(name, dataTypeName, typeof(T), sourceOrdinal, table, sourceName, sourceType)
{
    /// <summary>Reads the value of the current row. False when it is null.</summary>
    public abstract bool TryGet(DbDataReader source, out T value);

    public override TResult Create<TResult>(IBulkColumnFactory<TResult> factory) => factory.Create(this);
}

/// <summary>A column of a value type, read as its nullable form.</summary>
internal sealed class ValueBulkColumn<T>(string name, string dataTypeName, int sourceOrdinal,
    string table, string sourceName, Type sourceType, Func<DbDataReader, T?> read)
    : BulkColumn<T>(name, dataTypeName, sourceOrdinal, table, sourceName, sourceType)
    where T : struct
{
    public override bool TryGet(DbDataReader source, out T value)
    {
        try
        {
            T? result = read(source);
            value = result.GetValueOrDefault();
            return result.HasValue;
        }
        catch (Exception exception) when (IsConversionFailure(exception))
        {
            throw Failed(exception);
        }
    }

    public override object Boxed(DbDataReader source)
    {
        try
        {
            return read(source) is T value ? value : DBNull.Value;
        }
        catch (Exception exception) when (IsConversionFailure(exception))
        {
            throw Failed(exception);
        }
    }
}

/// <summary>A column of a reference type; null stands for a database null.</summary>
internal sealed class ReferenceBulkColumn<T>(string name, string dataTypeName, int sourceOrdinal,
    string table, string sourceName, Type sourceType, Func<DbDataReader, T?> read)
    : BulkColumn<T>(name, dataTypeName, sourceOrdinal, table, sourceName, sourceType)
    where T : class
{
    public override bool TryGet(DbDataReader source, out T value)
    {
        try
        {
            value = read(source)!;
            return value != null;
        }
        catch (Exception exception) when (IsConversionFailure(exception))
        {
            throw Failed(exception);
        }
    }

    public override object Boxed(DbDataReader source)
    {
        try
        {
            return read(source) ?? (object)DBNull.Value;
        }
        catch (Exception exception) when (IsConversionFailure(exception))
        {
            throw Failed(exception);
        }
    }
}

/// <summary>
/// Works out what a bulk insert writes: the destination table's columns,
/// which source column feeds each, and how each value is read. Then hands
/// the work to the writer for the connection's provider.
/// </summary>
internal static class BulkPlan
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

    /// <summary>The name of the savepoint a write inside the caller's transaction is made under.</summary>
    private const string Savepoint = "isomerace_bulk";

    /// <summary>The query whose result describes the table's columns and holds no rows.</summary>
    public static string SchemaQuery(string table) => $"select * from {table} where 1 = 0";

    /// <summary>
    /// The columns to write: every source column that has a destination
    /// column, less those the database fills itself (unless
    /// <paramref name="keepIdentity"/>) and those it cannot write.
    /// </summary>
    /// <param name="table">The table as written in SQL, for messages.</param>
    /// <param name="destination">The table's columns, from <see cref="Destination"/> and <see cref="Refine"/>.</param>
    /// <param name="source">The rows to write, before their first row.</param>
    /// <param name="keepIdentity">Whether identity values come from the source.</param>
    public static BulkColumn[] Columns(string table, TableColumn[] destination, DbDataReader source, bool keepIdentity)
    {
        Column[] named = new Column[destination.Length];
        for (int j = 0; j < destination.Length; j++)
        {
            named[j] = new Column(destination[j].Name, destination[j].Type);
        }

        ColumnLookup lookup = new(named);
        int[] fedBy = new int[destination.Length];
        Array.Fill(fedBy, -1);
        List<string> homeless = [];

        for (int i = 0; i < source.FieldCount; i++)
        {
            string name = source.GetName(i);
            int j = lookup.Find([name]);

            if (j < 0)
            {
                homeless.Add(name);
            }
            else if (fedBy[j] >= 0)
            {
                throw new InvalidOperationException(
                    $"The source columns '{source.GetName(fedBy[j])}' and '{name}' both go to column '{destination[j].Name}' of {table}. "
                    + "Leave one of them out, or rename it.");
            }
            else
            {
                fedBy[j] = i;
            }
        }

        if (homeless.Count > 0)
        {
            throw new InvalidOperationException(
                $"{table} has no column for the source columns {Names(homeless)}. "
                + $"Its columns are {Names(destination.Select(column => column.Name))}. Rename the source columns or leave them out.");
        }

        List<BulkColumn> columns = [];

        for (int j = 0; j < destination.Length; j++)
        {
            TableColumn column = destination[j];

            // An identity column is often read-only as well; keepIdentity decides for it.
            if (fedBy[j] >= 0 && (column.Generated ? keepIdentity : !column.ReadOnly))
            {
                columns.Add(Create(table, column, source, fedBy[j]));
            }
        }

        return columns.Count > 0
            ? [.. columns]
            : throw new InvalidOperationException(
                $"Nothing to insert into {table}: the source's columns all go to columns that the database fills itself "
                + "or that cannot be written. Pass keepIdentity: true to write identity values.");
    }

    /// <summary>
    /// Writes the rows with the writer for the connection's provider. Returns
    /// the number of rows written: all of them, or none when it fails. Inside a
    /// transaction of the caller's that has savepoints (SQL Server's and
    /// MySQL's have, though they may not say so), the rows are written inside a
    /// savepoint: when the write fails the transaction goes back to what it
    /// was, and stays usable. Without one the write has a transaction of its own.
    /// </summary>
    public static long Write(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity)
    {
        if (transaction != null)
        {
            return HasSavepoints(transaction)
                ? WriteUnderSavepoint(connection, table, columns, source, transaction, commandTimeout, keepIdentity)
                : WriteRows(connection, table, columns, source, transaction, commandTimeout, keepIdentity);
        }

        if (WritesInOneStep(connection))
        {
            return WriteRows(connection, table, columns, source, null, commandTimeout, keepIdentity);
        }

        // Disposing a transaction that was not committed rolls it back.
        using DbTransaction? own = Begin(connection);

        if (own == null)
        {
            return WriteUnderSavepoint(connection, table, columns, source, null, commandTimeout, keepIdentity);
        }

        long rows = WriteRows(connection, table, columns, source, own, commandTimeout, keepIdentity);
        own.Commit();
        return rows;
    }

    /// <summary>As <see cref="Write"/>, without blocking.</summary>
    public static async Task<long> WriteAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity, CancellationToken cancellationToken)
    {
        if (transaction != null)
        {
            return await (HasSavepoints(transaction)
                ? WriteUnderSavepointAsync(connection, table, columns, source, transaction, commandTimeout, keepIdentity, cancellationToken)
                : WriteRowsAsync(connection, table, columns, source, transaction, commandTimeout, keepIdentity, cancellationToken))
                .ConfigureAwait(false);
        }

        if (WritesInOneStep(connection))
        {
            return await WriteRowsAsync(connection, table, columns, source, null, commandTimeout, keepIdentity, cancellationToken)
                .ConfigureAwait(false);
        }

#if !NETSTANDARD2_0
        await
#endif
        using DbTransaction? own = await BeginAsync(connection, cancellationToken).ConfigureAwait(false);

        if (own == null)
        {
            return await WriteUnderSavepointAsync(connection, table, columns, source, null, commandTimeout, keepIdentity, cancellationToken)
                .ConfigureAwait(false);
        }

        long rows = await WriteRowsAsync(connection, table, columns, source, own, commandTimeout, keepIdentity, cancellationToken)
            .ConfigureAwait(false);
        await own.CommitAsync(cancellationToken).ConfigureAwait(false);
        return rows;
    }

    /// <summary>Whether the provider's bulk interface writes all the rows or none by itself: SQL Server's and PostgreSQL's.</summary>
    private static bool WritesInOneStep(DbConnection connection)
        => Provider(connection) is BulkProvider.SqlServer or BulkProvider.Postgres;

    /// <summary>
    /// Begins the write's own transaction. Null when the connection is in one
    /// that is not the caller's to pass, that of a <c>TransactionScope</c>:
    /// MySQL's provider refuses to begin another there, and the rows then
    /// belong to that one, under a savepoint.
    /// </summary>
    private static DbTransaction? Begin(DbConnection connection)
    {
        try
        {
            return connection.BeginTransaction();
        }
        catch (InvalidOperationException) when (MySqlRules.Owns(connection))
        {
            return null;
        }
    }

    /// <summary>As <see cref="Begin"/>, without blocking.</summary>
    private static async Task<DbTransaction?> BeginAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (MySqlRules.Owns(connection))
        {
            return null;
        }
    }

    /// <summary>Writes the rows inside a savepoint of the transaction that the connection is in.</summary>
    private static long WriteUnderSavepoint(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity)
    {
        Mark(connection, transaction);
        long rows;

        try
        {
            rows = WriteRows(connection, table, columns, source, transaction, commandTimeout, keepIdentity);
        }
        catch
        {
            try
            {
                Undo(connection, transaction);
            }
            catch (Exception)
            {
                // The write's own error is the one to report.
            }

            throw;
        }

        Release(connection, transaction);
        return rows;
    }

    /// <summary>As <see cref="WriteUnderSavepoint"/>, without blocking.</summary>
    private static async Task<long> WriteUnderSavepointAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity, CancellationToken cancellationToken)
    {
        await MarkAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        long rows;

        try
        {
            rows = await WriteRowsAsync(connection, table, columns, source, transaction, commandTimeout, keepIdentity,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                // Not with the caller's token: a cancelled call must still undo its rows.
                await UndoAsync(connection, transaction).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The write's own error is the one to report.
            }

            throw;
        }

        await ReleaseAsync(connection, transaction).ConfigureAwait(false);
        return rows;
    }

    /// <summary>
    /// Throws when SQL Server's bulk copy cannot take <paramref name="transaction"/>, before anything is read or written.
    /// </summary>
    /// <exception cref="ArgumentException">The connection is SQL Server's and the transaction is not the provider's own.</exception>
    public static void CheckTransaction(DbConnection connection, DbTransaction? transaction)
    {
        if (transaction != null && Provider(connection) == BulkProvider.SqlServer)
        {
            BulkSqlServer.Check(connection, transaction);
        }
    }

    private static bool HasSavepoints(DbTransaction transaction)
        => SavepointSql(transaction) != null || transaction.SupportsSavepoints;

    /// <summary>
    /// The statements that set the savepoint, go back to it and release it, for
    /// a database whose providers do not all have methods for that; null for
    /// any other. SQL Server has no release: its savepoint ends with the
    /// transaction. No transaction is one of MySQL's that <see cref="Begin"/> found.
    /// </summary>
    private static (string Mark, string Undo, string? Release)? SavepointSql(DbTransaction? transaction)
        => transaction != null && BulkSqlServer.Owns(transaction) ? ("save transaction " + Savepoint, "rollback transaction " + Savepoint, null)
            : transaction == null || MySqlRules.Names(transaction.GetType()) ? ("savepoint " + Savepoint, "rollback to savepoint " + Savepoint, "release savepoint " + Savepoint)
            : null;

    private static void Mark(DbConnection connection, DbTransaction? transaction)
    {
        if (SavepointSql(transaction) is { } sql)
        {
            Run(connection, transaction, sql.Mark);
        }
        else
        {
            transaction!.Save(Savepoint);
        }
    }

    private static Task MarkAsync(DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken)
        => SavepointSql(transaction) is { } sql
            ? RunAsync(connection, transaction, sql.Mark, cancellationToken)
            : transaction!.SaveAsync(Savepoint, cancellationToken);

    private static void Undo(DbConnection connection, DbTransaction? transaction)
    {
        if (SavepointSql(transaction) is { } sql)
        {
            Run(connection, transaction, sql.Undo);
        }
        else
        {
            transaction!.Rollback(Savepoint);
        }
    }

    /// <summary>Not with the caller's token: a cancelled call must still undo its rows.</summary>
    private static Task UndoAsync(DbConnection connection, DbTransaction? transaction)
        => SavepointSql(transaction) is { } sql
            ? RunAsync(connection, transaction, sql.Undo, CancellationToken.None)
            : transaction!.RollbackAsync(Savepoint, CancellationToken.None);

    private static void Release(DbConnection connection, DbTransaction? transaction)
    {
        if (SavepointSql(transaction) is { } sql)
        {
            if (sql.Release != null)
            {
                Run(connection, transaction, sql.Release);
            }

            return;
        }

        try
        {
            transaction!.Release(Savepoint);
        }
        catch (NotSupportedException)
        {
            // A provider that has savepoints but no release: the savepoint ends with the transaction.
        }
    }

    private static async Task ReleaseAsync(DbConnection connection, DbTransaction? transaction)
    {
        if (SavepointSql(transaction) is { } sql)
        {
            if (sql.Release != null)
            {
                await RunAsync(connection, transaction, sql.Release, CancellationToken.None).ConfigureAwait(false);
            }

            return;
        }

        try
        {
            await transaction!.ReleaseAsync(Savepoint, CancellationToken.None).ConfigureAwait(false);
        }
        catch (NotSupportedException)
        {
            // A provider that has savepoints but no release: the savepoint ends with the transaction.
        }
    }

    /// <summary>Runs one statement in the transaction, on the connection it belongs to: a class that wraps that one may be the caller's.</summary>
    private static void Run(DbConnection connection, DbTransaction? transaction, string sql)
    {
        using DbCommand command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }

    /// <summary>As <see cref="Run"/>, without blocking.</summary>
    private static async Task RunAsync(DbConnection connection, DbTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
#if !NETSTANDARD2_0
        await
#endif
        using DbCommand command = Command(connection, transaction, sql);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand Command(DbConnection connection, DbTransaction? transaction, string sql)
    {
        DbCommand command = (transaction?.Connection ?? connection).CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static long WriteRows(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity)
        => Provider(connection) switch
        {
            BulkProvider.SqlServer => BulkSqlServer.Write(connection, table, columns, source, transaction, commandTimeout, keepIdentity),
            BulkProvider.Postgres => BulkPostgres.Write(connection, table, columns, source, commandTimeout),
            BulkProvider.MySql => BulkMySql.Write(connection, table, columns, source, transaction, commandTimeout),
            _ => BulkStatements.Write(connection, table, columns, source, transaction, commandTimeout),
        };

    private static Task<long> WriteRowsAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity, CancellationToken cancellationToken)
        => Provider(connection) switch
        {
            BulkProvider.SqlServer => BulkSqlServer.WriteAsync(connection, table, columns, source, transaction,
                commandTimeout, keepIdentity, cancellationToken),
            BulkProvider.Postgres => BulkPostgres.WriteAsync(connection, table, columns, source, commandTimeout, cancellationToken),
            BulkProvider.MySql => BulkMySql.WriteAsync(connection, table, columns, source, transaction, commandTimeout, cancellationToken),
            _ => BulkStatements.WriteAsync(connection, table, columns, source, transaction, commandTimeout, cancellationToken),
        };

    private enum BulkProvider
    {
        SqlServer,
        Postgres,
        MySql,
        Other,
    }

    /// <summary>
    /// By the name of the connection's class: the library references no
    /// provider. SQL Server's and PostgreSQL's are sealed, so there is no
    /// derived class to look for; MySQL has several providers, all with its
    /// name in theirs. A class that wraps another connection is
    /// <see cref="BulkProvider.Other"/>.
    /// </summary>
    private static BulkProvider Provider(DbConnection connection) => connection.GetType().FullName switch
    {
        "Microsoft.Data.SqlClient.SqlConnection" or "System.Data.SqlClient.SqlConnection" => BulkProvider.SqlServer,
        "Npgsql.NpgsqlConnection" => BulkProvider.Postgres,
        string name when name.Contains("MySql", StringComparison.Ordinal) => BulkProvider.MySql,
        _ => BulkProvider.Other,
    };

    /// <summary>
    /// PostgreSQL's schema result says every column is read-only and none
    /// auto-incrementing, so its columns are described again from the
    /// catalog: <c>serial</c> and identity columns are generated, computed
    /// columns are read-only. MySQL's says nothing of computed columns, so
    /// its columns are described again too, and what it does say stands: the
    /// description of a view's columns leaves out that they are numbered.
    /// Other providers' columns are returned as they are.
    /// </summary>
    public static TableColumn[] Refine(DbConnection connection, string table, TableColumn[] columns,
        DbTransaction? transaction, int? commandTimeout)
    {
        BulkProvider provider = Provider(connection);

        if (provider is not (BulkProvider.Postgres or BulkProvider.MySql))
        {
            return columns;
        }

        using DbCommand command = CatalogCommand(connection, provider, table, transaction, commandTimeout);
        using DbDataReader catalog = command.ExecuteReader();
        Dictionary<string, (bool Generated, bool Computed)> flags = new(StringComparer.Ordinal);

        while (catalog.Read())
        {
            (string name, bool generated, bool computed) = Describe(catalog, provider);
            flags[name] = (generated, computed);
        }

        return Described(columns, flags);
    }

    /// <summary>As <see cref="Refine"/>, without blocking.</summary>
    public static async Task<TableColumn[]> RefineAsync(DbConnection connection, string table, TableColumn[] columns,
        DbTransaction? transaction, int? commandTimeout, CancellationToken cancellationToken)
    {
        BulkProvider provider = Provider(connection);

        if (provider is not (BulkProvider.Postgres or BulkProvider.MySql))
        {
            return columns;
        }

#if !NETSTANDARD2_0
        await
#endif
        using DbCommand command = CatalogCommand(connection, provider, table, transaction, commandTimeout);
#if !NETSTANDARD2_0
        await
#endif
        using DbDataReader catalog = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<string, (bool Generated, bool Computed)> flags = new(StringComparer.Ordinal);

        while (await catalog.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            (string name, bool generated, bool computed) = Describe(catalog, provider);
            flags[name] = (generated, computed);
        }

        return Described(columns, flags);
    }

    /// <summary>The column on the current row of the result of <see cref="CatalogCommand"/>.</summary>
    private static (string Name, bool Generated, bool Computed) Describe(DbDataReader catalog, BulkProvider provider)
        => provider == BulkProvider.MySql
            ? BulkMySql.Describe(catalog)
            : (catalog.GetString(0), catalog.GetBoolean(1), catalog.GetBoolean(2));

    private static DbCommand CatalogCommand(DbConnection connection, BulkProvider provider, string table,
        DbTransaction? transaction, int? commandTimeout)
    {
        DbCommand command = connection.CreateCommand();
        command.Transaction = transaction;

        if (commandTimeout is int seconds)
        {
            command.CommandTimeout = seconds;
        }

        if (provider == BulkProvider.MySql)
        {
            command.CommandText = BulkMySql.CatalogQuery(table);
            return command;
        }

        command.CommandText = """
            select a.attname,
                   a.attidentity <> '' or exists (
                       select 1 from pg_attrdef d
                       where d.adrelid = a.attrelid and d.adnum = a.attnum and pg_get_expr(d.adbin, d.adrelid) like 'nextval(%'),
                   a.attgenerated <> ''
            from pg_attribute a
            where a.attrelid = @table::text::regclass and a.attnum > 0 and not a.attisdropped
            """;

        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        return command;
    }

    private static TableColumn[] Described(TableColumn[] columns, Dictionary<string, (bool Generated, bool Computed)> flags)
    {
        TableColumn[] described = new TableColumn[columns.Length];

        for (int i = 0; i < columns.Length; i++)
        {
            described[i] = flags.TryGetValue(columns[i].Name, out (bool Generated, bool Computed) flag)
                ? columns[i] with { Generated = flag.Generated || (columns[i].IsMySql && columns[i].Generated), ReadOnly = flag.Computed }
                : columns[i] with { ReadOnly = false };
        }

        return described;
    }

    /// <summary>
    /// The table's columns from the schema of a result that has them all.
    /// What a provider leaves out of the schema is taken from the reader, or
    /// taken as false. The schema has the result's columns in their order: the
    /// ordinals it gives them are not used, as a provider may count from one.
    /// A table whose columns are all reported read-only is a
    /// provider that reports every column so (no table has only columns it
    /// cannot write): the flag is then ignored.
    /// </summary>
    /// <param name="connection">The connection the schema came from.</param>
    /// <param name="schema">The schema result of <see cref="SchemaQuery"/>.</param>
    public static TableColumn[] Destination(DbConnection connection, DbDataReader schema)
    {
        ReadOnlyCollection<DbColumn> described = schema.GetColumnSchema();
        TableColumn[] columns = new TableColumn[described.Count];
        bool general = Provider(connection) == BulkProvider.Other;
        bool isMySql = MySqlRules.Owns(connection);
        bool allReadOnly = true;

        for (int i = 0; i < columns.Length; i++)
        {
            DbColumn column = described[i];
            string dataTypeName = string.IsNullOrEmpty(column.DataTypeName) ? schema.GetDataTypeName(i) : column.DataTypeName;
            Type? reported = column.DataType;
            Type type = reported ?? schema.GetFieldType(i);

            if (general && (reported == null || reported == typeof(string)) && StandardTypes.Find(dataTypeName) is Type standard)
            {
                type = standard;
            }

            columns[i] = new TableColumn(
                string.IsNullOrEmpty(column.ColumnName) ? schema.GetName(i) : column.ColumnName,
                Nullable.GetUnderlyingType(type) ?? type,
                dataTypeName,
                column.IsAutoIncrement == true || column.IsIdentity == true,
                column.IsReadOnly == true,
                isMySql);
            allReadOnly &= column.IsReadOnly == true;
        }

        if (allReadOnly)
        {
            for (int i = 0; i < columns.Length; i++)
            {
                columns[i] = columns[i] with { ReadOnly = false };
            }
        }

        return columns;
    }

    /// <summary>
    /// The column that reads source column <paramref name="ordinal"/> as the
    /// destination's type. The engine converts where the types differ. A
    /// type that is not a single value to the engine (<see cref="object"/>
    /// for <c>sql_variant</c>, a provider's own structures) is passed on as
    /// the source holds it.
    /// </summary>
    private static BulkColumn Create(string table, TableColumn destination, DbDataReader source, int ordinal)
    {
        if (destination.IsMySql && BulkMySql.Create(table, destination, source, ordinal) is BulkColumn own)
        {
            return own;
        }

        Type type = destination.Type;
        bool passed = type == typeof(object) || !TargetBinding.IsScalar(type);
        string name = source.GetName(ordinal);
        Type sourceType = source.GetFieldType(ordinal);

        if (!passed && !Converts(source, sourceType, type))
        {
            throw new InvalidOperationException(
                $"The source column '{name}' ({sourceType.Name}) cannot be written to column '{destination.Name}' "
                + $"({type.Name}) of {table}: there is no conversion from {sourceType.Name} to {type.Name}.");
        }

#if NETSTANDARD2_0
        // A column declared date holds the day only. Where there is no DateOnly to write, the day is written as the text it would give.
        if (type == typeof(string) && StandardTypes.IsDate(destination.DataTypeName) && (Nullable.GetUnderlyingType(sourceType) ?? sourceType) == typeof(DateTime))
        {
            return new ReferenceBulkColumn<string>(destination.Name, destination.DataTypeName, ordinal, table, name, sourceType,
                reader => reader.IsDBNull(ordinal) ? null : reader.GetDateTime(ordinal).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }

#endif
        string method = type.IsValueType
            ? passed ? nameof(PassedValue) : nameof(ConvertedValue)
            : passed ? nameof(PassedReference) : nameof(ConvertedReference);

        try
        {
            return (BulkColumn)typeof(BulkPlan).GetMethod(method, Private)!.MakeGenericMethod(type)
                .Invoke(null, [table, destination, source, ordinal])!;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is Exception inner)
        {
            throw new InvalidOperationException(
                $"The source column '{name}' ({sourceType.Name}) cannot be written to "
                + $"column '{destination.Name}' ({type.Name}) of {table}: {inner.Message}",
                inner);
        }
    }

    /// <summary>
    /// Whether a value the source reports as <paramref name="from"/> can be
    /// made a <paramref name="to"/>. The source's type is not known when it
    /// is <see cref="object"/>, and then the value decides. A CSV file's
    /// columns report text, and its reader parses each as the type asked for.
    /// </summary>
    private static bool Converts(DbDataReader source, Type from, Type to)
    {
        from = Nullable.GetUnderlyingType(from) ?? from;

        return from == typeof(object)
            || (source is CsvReader && CsvReader.Parses(to))
            || ValueConversion.Find(from, to).Kind is not (ConversionKind.None or ConversionKind.Runtime);
    }

    internal static BulkColumn ConvertedValue<T>(string table, TableColumn destination, DbDataReader source, int ordinal) where T : struct
        => new ValueBulkColumn<T>(destination.Name, destination.DataTypeName, ordinal, table,
            source.GetName(ordinal), source.GetFieldType(ordinal), RowMappers<T?>.For(source, ordinal, 1));

    private static BulkColumn ConvertedReference<T>(string table, TableColumn destination, DbDataReader source, int ordinal) where T : class
        => new ReferenceBulkColumn<T>(destination.Name, destination.DataTypeName, ordinal, table,
            source.GetName(ordinal), source.GetFieldType(ordinal), RowMappers<T?>.For(source, ordinal, 1));

    private static BulkColumn PassedValue<T>(string table, TableColumn destination, DbDataReader source, int ordinal) where T : struct
        => new ValueBulkColumn<T>(destination.Name, destination.DataTypeName, ordinal, table,
            source.GetName(ordinal), source.GetFieldType(ordinal),
            reader => reader.IsDBNull(ordinal) ? null : Conversions.Unbox<T>(reader.GetValue(ordinal)));

    private static BulkColumn PassedReference<T>(string table, TableColumn destination, DbDataReader source, int ordinal) where T : class
        => new ReferenceBulkColumn<T>(destination.Name, destination.DataTypeName, ordinal, table,
            source.GetName(ordinal), source.GetFieldType(ordinal),
            reader => reader.IsDBNull(ordinal) ? null : Conversions.Unbox<T>(reader.GetValue(ordinal)));

    /// <summary>An identifier quoted with <paramref name="quote"/>; the quote inside it doubled.</summary>
    public static string Quote(string name, char quote)
        => quote + name.Replace(quote.ToString(), new string(quote, 2), StringComparison.Ordinal) + quote;

    private static string Names(IEnumerable<string> names) => string.Join(", ", names.Select(name => $"'{name}'"));
}

/// <summary>
/// The CLR type of a standard SQL type name. Some providers (SQLite) report
/// <see cref="string"/> for every column they do not know a CLR type for, so
/// a column declared <c>boolean</c> or <c>datetime</c> reads as text, and a
/// <c>bool</c> would be written as the text <c>True</c>. The name the table
/// was declared with says what the column holds.
/// </summary>
internal static class StandardTypes
{
    private static readonly FrozenDictionary<string, Type> Known = new Dictionary<string, Type>
    {
        ["boolean"] = typeof(bool),
        ["bool"] = typeof(bool),
        ["bit"] = typeof(bool),
        ["int"] = typeof(long),
        ["integer"] = typeof(long),
        ["tinyint"] = typeof(long),
        ["smallint"] = typeof(long),
        ["mediumint"] = typeof(long),
        ["bigint"] = typeof(long),
        ["int2"] = typeof(long),
        ["int4"] = typeof(long),
        ["int8"] = typeof(long),
        ["real"] = typeof(double),
        ["float"] = typeof(double),
        ["double"] = typeof(double),
        ["double precision"] = typeof(double),
        ["numeric"] = typeof(decimal),
        ["decimal"] = typeof(decimal),
        ["money"] = typeof(decimal),
        ["currency"] = typeof(decimal),
        ["datetime"] = typeof(DateTime),
        ["datetime2"] = typeof(DateTime),
        ["smalldatetime"] = typeof(DateTime),
        ["timestamp"] = typeof(DateTime),
#if !NETSTANDARD2_0
        ["date"] = typeof(DateOnly),
#endif
        ["uuid"] = typeof(Guid),
        ["guid"] = typeof(Guid),
        ["uniqueidentifier"] = typeof(Guid),
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

#if NETSTANDARD2_0
    /// <summary>Whether a database type name is <c>date</c>, ignoring case and anything in parentheses.</summary>
    public static bool IsDate(string dataTypeName)
    {
        int open = dataTypeName.IndexOf('(', StringComparison.Ordinal);
        return string.Equals((open < 0 ? dataTypeName : dataTypeName[..open]).Trim(), "date", StringComparison.OrdinalIgnoreCase);
    }

#endif
    /// <summary>
    /// The type for a database type name, ignoring case and anything in
    /// parentheses (<c>decimal(10,2)</c>); null when the name is not a standard one.
    /// </summary>
    public static Type? Find(string dataTypeName)
    {
        int open = dataTypeName.IndexOf('(', StringComparison.Ordinal);
        string name = (open < 0 ? dataTypeName : dataTypeName[..open]).Trim();
        return Known.GetValueOrDefault(name);
    }
}

/// <summary>
/// Writes rows with one prepared insert statement per row, inside one
/// transaction: for any provider without a writer of its own (SQLite, a
/// connection that wraps another). With the statement prepared and one
/// transaction around it, this is the fastest way SQLite has.
/// </summary>
internal static class BulkStatements
{
    public static long Write(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout)
    {
        using DbCommand command = Command(connection, table, columns, 1, transaction, commandTimeout);
        DbParameter[] parameters = Parameters(command, columns, 1);

        Prepare(command);
        long rows = 0;

        while (source.Read())
        {
            for (int j = 0; j < columns.Length; j++)
            {
                SetValue(parameters[j], columns[j].Boxed(source));
            }

            command.ExecuteNonQuery();
            rows++;
        }

        return rows;
    }

    public static async Task<long> WriteAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, CancellationToken cancellationToken)
    {
#if !NETSTANDARD2_0
        await
#endif
        using DbCommand command = Command(connection, table, columns, 1, transaction, commandTimeout);
        DbParameter[] parameters = Parameters(command, columns, 1);

        await PrepareAsync(command, cancellationToken).ConfigureAwait(false);
        long rows = 0;

        while (await source.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            for (int j = 0; j < columns.Length; j++)
            {
                SetValue(parameters[j], columns[j].Boxed(source));
            }

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            rows++;
        }

        return rows;
    }

    /// <summary>
    /// Prepares a statement where the provider can. One that cannot prepare it
    /// runs it as it is: SQL Server refuses unsized text parameters, Npgsql
    /// untyped ones.
    /// </summary>
    public static void Prepare(DbCommand command)
    {
        try
        {
            command.Prepare();
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            // It runs as it is.
        }
    }

    /// <summary>As <see cref="Prepare"/>, without blocking.</summary>
    public static async Task PrepareAsync(DbCommand command, CancellationToken cancellationToken)
    {
        try
        {
            await command.PrepareAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            // It runs as it is.
        }
    }

    /// <summary>
    /// <c>insert into table ("a", "b") values (@p0, @p1), (@p2, @p3)</c>, with
    /// <paramref name="rows"/> rows of one parameter per column. MySQL quotes
    /// names with backticks; Oracle marks parameters with a colon.
    /// </summary>
    public static DbCommand Command(DbConnection connection, string table, BulkColumn[] columns, int rows,
        DbTransaction? transaction, int? commandTimeout)
    {
        DbCommand command = connection.CreateCommand();
        char quote = MySqlRules.Owns(command) ? '`' : '"';
        char marker = Marker(command);
        StringBuilder text = new($"insert into {table} (");

        for (int j = 0; j < columns.Length; j++)
        {
            text.Append(j > 0 ? ", " : "").Append(BulkPlan.Quote(columns[j].Name, quote));
        }

        text.Append(") values ");

        for (int i = 0; i < rows; i++)
        {
            text.Append(i > 0 ? ", (" : "(");

            for (int j = 0; j < columns.Length; j++)
            {
                text.Append(j > 0 ? ", " : "").Append(marker).Append('p').Append((i * columns.Length) + j);
            }

            text.Append(')');
        }

        command.CommandText = text.ToString();

        if (transaction != null)
        {
            command.Transaction = transaction;
        }

        if (commandTimeout is int seconds)
        {
            command.CommandTimeout = seconds;
        }

        return command;
    }

    /// <summary>By the class of the parameters, as <see cref="MySqlRules.Owns(DbCommand)"/> is.</summary>
    private static char Marker(DbCommand command)
        => (command.CreateParameter().GetType().FullName ?? "").Contains("Oracle", StringComparison.Ordinal) ? ':' : '@';

    /// <summary>
    /// Gives a command of <see cref="Command"/> its parameters, one per column
    /// for each row, each null. For MySQL each has the type of its column from
    /// the start: a provider of its sends every value as the type that the
    /// parameter had when the statement was prepared.
    /// </summary>
    public static DbParameter[] Parameters(DbCommand command, BulkColumn[] columns, int rows)
    {
        char marker = Marker(command);
        bool typed = MySqlRules.Owns(command);
        DbParameter[] parameters = new DbParameter[rows * columns.Length];

        for (int j = 0; j < parameters.Length; j++)
        {
            DbParameter parameter = command.CreateParameter();

            // Named as it stands in the statement, marker included: a provider that is given the
            // bare name (SQLite) tries each marker in turn, for every parameter of every row.
            parameter.ParameterName = marker + "p" + j;
            parameter.Value = DBNull.Value;

            if (typed && ParameterBinder.TypeOf(columns[j % columns.Length].Type) is DbType type)
            {
                parameter.DbType = type;
            }

            command.Parameters.Add(parameter);
            parameters[j] = parameter;
        }

        return parameters;
    }

    /// <summary>A value as parameters get it elsewhere: with the database type registered for its type, if any.</summary>
    public static void SetValue(DbParameter parameter, object value)
    {
        if (value is DBNull)
        {
            parameter.Value = value;
        }
        else
        {
            ParameterBinder.SetValue(parameter, value);
        }
    }
}

/// <summary>
/// The source rows as the destination table wants them, for writers that
/// pull rows from a reader (SQL Server's bulk copy): one field per column to
/// write, named and typed as the destination column, its value read from the
/// source and converted. Reading moves the source. Closing this reader
/// leaves the source open: its owner closes it.
/// </summary>
internal sealed class BulkReader(DbDataReader source, BulkColumn[] columns) : DbDataReader
{
    private bool _closed;

    /// <summary>The rows handed out so far.</summary>
    public long Rows { get; private set; }

    public override int FieldCount => columns.Length;

    public override int Depth => 0;

    public override bool HasRows => source.HasRows;

    public override bool IsClosed => _closed;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => GetValue(GetOrdinal(name));

    public override bool Read()
    {
        if (!source.Read())
        {
            return false;
        }

        Rows++;
        return true;
    }

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (!await source.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        Rows++;
        return true;
    }

    public override bool NextResult() => false;

    public override void Close() => _closed = true;

    public override string GetName(int ordinal) => columns[ordinal].Name;

    public override int GetOrdinal(string name)
    {
        for (int j = 0; j < columns.Length; j++)
        {
            if (string.Equals(columns[j].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return j;
            }
        }

        throw new IndexOutOfRangeException($"There is no column '{name}'.");
    }

    public override Type GetFieldType(int ordinal) => columns[ordinal].Type;

    public override string GetDataTypeName(int ordinal) => columns[ordinal].DataTypeName;

    public override bool IsDBNull(int ordinal) => columns[ordinal].IsNull(source);

    public override object GetValue(int ordinal) => columns[ordinal].Boxed(source);

    public override int GetValues(object[] values)
    {
        int count = Math.Min(values.Length, columns.Length);
        for (int j = 0; j < count; j++)
        {
            values[j] = columns[j].Boxed(source);
        }

        return count;
    }

    /// <summary>Typed and without boxing when <typeparamref name="T"/> is the column's type.</summary>
    public override T GetFieldValue<T>(int ordinal)
    {
        if (columns[ordinal] is not BulkColumn<T> typed)
        {
            return (T)GetValue(ordinal);
        }

        return typed.TryGet(source, out T value)
            ? value
            : throw new InvalidCastException($"Column '{typed.Name}' is null on this row.");
    }

    public override bool GetBoolean(int ordinal) => GetFieldValue<bool>(ordinal);

    public override byte GetByte(int ordinal) => GetFieldValue<byte>(ordinal);

    public override char GetChar(int ordinal) => GetFieldValue<char>(ordinal);

    public override DateTime GetDateTime(int ordinal) => GetFieldValue<DateTime>(ordinal);

    public override decimal GetDecimal(int ordinal) => GetFieldValue<decimal>(ordinal);

    public override double GetDouble(int ordinal) => GetFieldValue<double>(ordinal);

    public override float GetFloat(int ordinal) => GetFieldValue<float>(ordinal);

    public override Guid GetGuid(int ordinal) => GetFieldValue<Guid>(ordinal);

    public override short GetInt16(int ordinal) => GetFieldValue<short>(ordinal);

    public override int GetInt32(int ordinal) => GetFieldValue<int>(ordinal);

    public override long GetInt64(int ordinal) => GetFieldValue<long>(ordinal);

    public override string GetString(int ordinal) => GetFieldValue<string>(ordinal);

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
        => Copy(GetFieldValue<byte[]>(ordinal), dataOffset, buffer, bufferOffset, length);

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
        => Copy(GetFieldValue<string>(ordinal).ToCharArray(), dataOffset, buffer, bufferOffset, length);

    /// <summary>The value at once, where the base class would read it again for every chunk.</summary>
    public override Stream GetStream(int ordinal) => new MemoryStream(GetFieldValue<byte[]>(ordinal), writable: false);

    public override TextReader GetTextReader(int ordinal) => new StringReader(GetFieldValue<string>(ordinal));

    public override IEnumerator GetEnumerator() => new DbEnumerator(this);

    private static long Copy<TItem>(TItem[] value, long dataOffset, TItem[]? buffer, int bufferOffset, int length)
    {
        if (buffer == null)
        {
            return value.Length;
        }

        int count = (int)Math.Clamp(value.Length - dataOffset, 0, length);
        Array.Copy(value, dataOffset, buffer, bufferOffset, count);
        return count;
    }
}
