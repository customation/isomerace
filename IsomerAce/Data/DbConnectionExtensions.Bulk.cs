using System.Data;
using System.Data.Common;

namespace IsomerAce.Data;

// Bulk inserts: rows from a reader (another query, a CSV file) or from
// objects, written to a table in one operation.
public static partial class DbConnectionExtensions
{
    /// <summary>
    /// Writes all remaining rows of <paramref name="rows"/> to
    /// <paramref name="table"/>, and returns the number of rows written. The
    /// rows are read one at a time and written as they come; none are held in
    /// memory but those of the statement being filled on MySQL.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each column of the rows goes to the table's column of the same name:
    /// matched ignoring case, and failing that ignoring underscores too, so
    /// <c>order_id</c> goes to <c>OrderId</c>. Each value is converted to
    /// the type of its table column as a query's values are converted to
    /// members. A table column that the rows do not have is left out of the
    /// insert, so its default applies.
    /// </para>
    /// <para>
    /// Identity and auto-increment columns are left out, and the database
    /// numbers the rows, unless <paramref name="keepIdentity"/> is true.
    /// Computed and row version columns are always left out.
    /// </para>
    /// <para>
    /// All rows are written or none. With <paramref name="transaction"/> the
    /// rows are written inside a savepoint where the provider has savepoints
    /// (SQL Server, PostgreSQL, MySQL, SQLite), so a failed call leaves the
    /// transaction as it was, and usable; where it has none, the rows written
    /// before the failure stay in the transaction and the caller rolls it
    /// back. With SQL Server the transaction must be the provider's own
    /// <c>SqlTransaction</c>. Without a transaction, SQL Server's bulk
    /// copy runs in a transaction of its own, PostgreSQL's <c>COPY</c> is a
    /// single statement, and other databases get their inserts inside a
    /// transaction that is committed after the last row. MySQL undoes rows only
    /// in tables of an engine with transactions, such as InnoDB, and a deadlock
    /// there ends the caller's whole transaction: begin it again. Inside a
    /// <c>TransactionScope</c> MySQL's rows belong to the scope's transaction.
    /// </para>
    /// <para>
    /// SQL Server is written with <c>SqlBulkCopy</c>, constraints checked and
    /// triggers fired as for an insert; PostgreSQL (version 12 or later) with
    /// binary <c>COPY</c>; MySQL with inserts of many rows; any other database
    /// with one prepared insert statement, run once per row. No provider package is needed beyond the one the connection
    /// comes from. Columns that SQLite declares with a standard type name
    /// (<c>boolean</c>, <c>datetime</c>, <c>decimal(10,2)</c>, ...) are
    /// written as that type, as a parameter of that type would be.
    /// </para>
    /// <para>
    /// The rows' column names choose which table columns are written. Rows
    /// from an untrusted source, a file for one, must not be written to a
    /// table that has columns the source must not set.
    /// </para>
    /// <para>
    /// The reader is not disposed: its owner disposes it. It must not be
    /// reading from <paramref name="connection"/> itself.
    /// </para>
    /// </remarks>
    /// <param name="connection">The connection to write to. Opened for the call when it is closed.</param>
    /// <param name="table">
    /// The table's name as it is written in a query, with its schema and
    /// quotes where it needs them: <c>dbo.Orders</c>, <c>"Order Lines"</c>.
    /// It is put into SQL as it is: it must never come from a user's input.
    /// </param>
    /// <param name="rows">The rows to write, read from where the reader is.</param>
    /// <param name="transaction">The transaction to write in.</param>
    /// <param name="commandTimeout">
    /// Seconds each command may run. SQL Server's bulk copy takes it for the
    /// whole copy, and has no limit when it is null; PostgreSQL's
    /// <c>COPY</c> takes it for each read and write on the connection; zero
    /// is no limit.
    /// </param>
    /// <param name="keepIdentity">Whether identity values come from the rows, rather than from the database.</param>
    /// <exception cref="InvalidOperationException">
    /// A column of the rows has no column in the table, two columns of the
    /// rows go to the same table column, a column's type cannot be converted
    /// to its table column's type, or no column is left to write.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The connection is SQL Server's and <paramref name="transaction"/> is not the provider's own transaction class.
    /// </exception>
    /// <exception cref="DataException">
    /// A value cannot be converted to its table column's type. The message
    /// names both columns.
    /// </exception>
    public static long BulkInsert(this DbConnection connection, string table, DbDataReader rows,
        DbTransaction? transaction = null, int? commandTimeout = null, bool keepIdentity = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentNullException.ThrowIfNull(rows);
        BulkPlan.CheckTransaction(connection, transaction);

        bool close = Open(connection);
        try
        {
            TableColumn[] destination;

            using (DbCommand command = CreateCommand(connection, BulkPlan.SchemaQuery(table), null, transaction, commandTimeout, null))
            using (DbDataReader schema = command.ExecuteReader(CommandBehavior.SchemaOnly))
            {
                destination = BulkPlan.Destination(connection, schema);
            }

            BulkColumn[] columns = BulkPlan.Columns(
                table, BulkPlan.Refine(connection, table, destination, transaction, commandTimeout), rows, keepIdentity);

            return BulkPlan.Write(connection, table, columns, rows, transaction, commandTimeout, keepIdentity);
        }
        finally
        {
            Close(connection, close);
        }
    }

    /// <summary>
    /// Writes <paramref name="rows"/> to <paramref name="table"/>, one row per
    /// object, and returns the number of rows written. The objects are read
    /// one at a time as they are written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each public property or field of <typeparamref name="T"/> that holds a
    /// single value (a number, text, a date, an enum, ...) is a column, named
    /// by its <see cref="SourceNameAttribute"/> or <c>[Column]</c> name when
    /// it has one, else by its own name. An array is a single value too: a
    /// database can have array columns. Members that hold objects or other
    /// collections, and members marked <c>[NotMapped]</c>, are left out. A
    /// value of a type registered with <see cref="ParameterConversions.Add"/>
    /// is written as that conversion makes it. Conversions are registered
    /// before the first bulk insert of a type: the columns of a type are
    /// worked out once.
    /// </para>
    /// <para>
    /// Columns are matched, converted and written as
    /// <see cref="BulkInsert(DbConnection, string, DbDataReader, DbTransaction?, int?, bool)"/>
    /// describes.
    /// </para>
    /// </remarks>
    /// <param name="connection">The connection to write to. Opened for the call when it is closed.</param>
    /// <param name="table">
    /// The table's name as it is written in a query, with its schema and
    /// quotes where it needs them: <c>dbo.Orders</c>, <c>"Order Lines"</c>.
    /// It is put into SQL as it is: it must never come from a user's input.
    /// </param>
    /// <param name="rows">The objects to write.</param>
    /// <param name="transaction">The transaction to write in.</param>
    /// <param name="commandTimeout">
    /// Seconds each command may run. SQL Server's bulk copy takes it for the
    /// whole copy, and has no limit when it is null; PostgreSQL's
    /// <c>COPY</c> takes it for each read and write on the connection; zero
    /// is no limit.
    /// </param>
    /// <param name="keepIdentity">Whether identity values come from the objects, rather than from the database.</param>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a single value (<c>int</c>, <c>string</c>), or has no member that holds one.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A column of the objects has no column in the table, a member's type
    /// cannot be converted to its table column's type, or no column is left to write.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The connection is SQL Server's and <paramref name="transaction"/> is not the provider's own transaction class.
    /// </exception>
    /// <exception cref="DataException">
    /// A value cannot be converted to its table column's type. The message
    /// names both columns.
    /// </exception>
    public static long BulkInsert<T>(this DbConnection connection, string table, IEnumerable<T> rows,
        DbTransaction? transaction = null, int? commandTimeout = null, bool keepIdentity = false)
    {
        ArgumentNullException.ThrowIfNull(rows);

        using ObjectReader<T> reader = new(rows);
        return BulkInsert(connection, table, reader, transaction, commandTimeout, keepIdentity);
    }

    /// <summary>
    /// Writes the rows of CSV data to <paramref name="table"/>, and returns the
    /// number of rows written. The data is opened for the call and closed when it
    /// returns, also when it fails; the rows are read and written one at a time.
    /// </summary>
    /// <remarks>
    /// As <see cref="BulkInsert(DbConnection, string, DbDataReader, DbTransaction?, int?, bool)"/>,
    /// with the columns of the file: each field is converted to its table column's type.
    /// </remarks>
    /// <param name="connection">The connection to write to. Opened for the call when it is closed.</param>
    /// <param name="table">
    /// The table's name as it is written in a query, with its schema and
    /// quotes where it needs them: <c>dbo.Orders</c>, <c>"Order Lines"</c>.
    /// It is put into SQL as it is: it must never come from a user's input.
    /// </param>
    /// <param name="rows">The CSV data: <c>Csv.File(path)</c> or <c>Csv.From(stream)</c>.</param>
    /// <param name="transaction">The transaction to write in.</param>
    /// <param name="commandTimeout">
    /// Seconds each command may run. SQL Server's bulk copy takes it for the
    /// whole copy, and has no limit when it is null; PostgreSQL's
    /// <c>COPY</c> takes it for each read and write on the connection; zero
    /// is no limit.
    /// </param>
    /// <param name="keepIdentity">Whether identity values come from the rows, rather than from the database.</param>
    /// <exception cref="FormatException">The data breaks the CSV format.</exception>
    /// <exception cref="InvalidOperationException">
    /// A column of the file has no column in the table, or no column is left to write.
    /// </exception>
    /// <exception cref="DataException">
    /// A value cannot be converted to its table column's type. The message
    /// names both columns.
    /// </exception>
    public static long BulkInsert(this DbConnection connection, string table, CsvInput rows,
        DbTransaction? transaction = null, int? commandTimeout = null, bool keepIdentity = false)
    {
        using CsvReader reader = rows.Open();
        return BulkInsert(connection, table, reader, transaction, commandTimeout, keepIdentity);
    }

    /// <summary>
    /// Writes all remaining rows of <paramref name="rows"/> to
    /// <paramref name="table"/>, and returns the number of rows written. The
    /// rows are read one at a time and written as they come; none are held in
    /// memory but those of the statement being filled on MySQL.
    /// </summary>
    /// <remarks>
    /// As <see cref="BulkInsert(DbConnection, string, DbDataReader, DbTransaction?, int?, bool)"/>.
    /// The reader is not disposed: its owner disposes it.
    /// </remarks>
    /// <param name="connection">The connection to write to. Opened for the call when it is closed.</param>
    /// <param name="table">
    /// The table's name as it is written in a query, with its schema and
    /// quotes where it needs them: <c>dbo.Orders</c>, <c>"Order Lines"</c>.
    /// It is put into SQL as it is: it must never come from a user's input.
    /// </param>
    /// <param name="rows">The rows to write, read from where the reader is.</param>
    /// <param name="transaction">The transaction to write in.</param>
    /// <param name="commandTimeout">
    /// Seconds each command may run. SQL Server's bulk copy takes it for the
    /// whole copy, and has no limit when it is null; PostgreSQL's
    /// <c>COPY</c> takes it for each read and write on the connection; zero
    /// is no limit.
    /// </param>
    /// <param name="keepIdentity">Whether identity values come from the rows, rather than from the database.</param>
    /// <param name="cancellationToken">
    /// Cancels the operation. It then fails like any other failed write: no
    /// rows are kept, except in a transaction without savepoints.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// A column of the rows has no column in the table, two columns of the
    /// rows go to the same table column, a column's type cannot be converted
    /// to its table column's type, or no column is left to write.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The connection is SQL Server's and <paramref name="transaction"/> is not the provider's own transaction class.
    /// </exception>
    /// <exception cref="DataException">
    /// A value cannot be converted to its table column's type. The message
    /// names both columns.
    /// </exception>
    public static async Task<long> BulkInsertAsync(this DbConnection connection, string table, DbDataReader rows,
        DbTransaction? transaction = null, int? commandTimeout = null, bool keepIdentity = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        ArgumentNullException.ThrowIfNull(rows);
        BulkPlan.CheckTransaction(connection, transaction);

        bool close = await OpenAsync(connection, cancellationToken).ConfigureAwait(false);
        try
        {
            TableColumn[] destination;

#if !NETSTANDARD2_0
            await
#endif
            using (DbCommand command = CreateCommand(connection, BulkPlan.SchemaQuery(table), null, transaction, commandTimeout, null))
#if !NETSTANDARD2_0
            await
#endif
            using (DbDataReader schema = await command
                .ExecuteReaderAsync(CommandBehavior.SchemaOnly, cancellationToken).ConfigureAwait(false))
            {
                destination = BulkPlan.Destination(connection, schema);
            }

            BulkColumn[] columns = BulkPlan.Columns(table,
                await BulkPlan.RefineAsync(connection, table, destination, transaction, commandTimeout, cancellationToken).ConfigureAwait(false),
                rows, keepIdentity);

            return await BulkPlan.WriteAsync(connection, table, columns, rows, transaction, commandTimeout, keepIdentity,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await CloseAsync(connection, close).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Writes <paramref name="rows"/> to <paramref name="table"/>, one row per
    /// object, and returns the number of rows written. The objects are read
    /// one at a time as they are written.
    /// </summary>
    /// <remarks>
    /// As <see cref="BulkInsert{T}(DbConnection, string, IEnumerable{T}, DbTransaction?, int?, bool)"/>.
    /// </remarks>
    /// <param name="connection">The connection to write to. Opened for the call when it is closed.</param>
    /// <param name="table">
    /// The table's name as it is written in a query, with its schema and
    /// quotes where it needs them: <c>dbo.Orders</c>, <c>"Order Lines"</c>.
    /// It is put into SQL as it is: it must never come from a user's input.
    /// </param>
    /// <param name="rows">The objects to write.</param>
    /// <param name="transaction">The transaction to write in.</param>
    /// <param name="commandTimeout">
    /// Seconds each command may run. SQL Server's bulk copy takes it for the
    /// whole copy, and has no limit when it is null; PostgreSQL's
    /// <c>COPY</c> takes it for each read and write on the connection; zero
    /// is no limit.
    /// </param>
    /// <param name="keepIdentity">Whether identity values come from the objects, rather than from the database.</param>
    /// <param name="cancellationToken">
    /// Cancels the operation. It then fails like any other failed write: no
    /// rows are kept, except in a transaction without savepoints.
    /// </param>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a single value (<c>int</c>, <c>string</c>), or has no member that holds one.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A column of the objects has no column in the table, a member's type
    /// cannot be converted to its table column's type, or no column is left to write.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The connection is SQL Server's and <paramref name="transaction"/> is not the provider's own transaction class.
    /// </exception>
    /// <exception cref="DataException">
    /// A value cannot be converted to its table column's type. The message
    /// names both columns.
    /// </exception>
    public static async Task<long> BulkInsertAsync<T>(this DbConnection connection, string table, IEnumerable<T> rows,
        DbTransaction? transaction = null, int? commandTimeout = null, bool keepIdentity = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);

#if !NETSTANDARD2_0
        await
#endif
        using ObjectReader<T> reader = new(rows);
        return await BulkInsertAsync(connection, table, reader, transaction, commandTimeout, keepIdentity, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// As <see cref="BulkInsert(DbConnection, string, CsvInput, DbTransaction?, int?, bool)"/>,
    /// without blocking: no read of the data is synchronous, the header's included.
    /// </summary>
    /// <param name="connection">The connection to write to. Opened for the call when it is closed.</param>
    /// <param name="table">
    /// The table's name as it is written in a query, with its schema and
    /// quotes where it needs them: <c>dbo.Orders</c>, <c>"Order Lines"</c>.
    /// It is put into SQL as it is: it must never come from a user's input.
    /// </param>
    /// <param name="rows">The CSV data: <c>Csv.File(path)</c> or <c>Csv.From(stream)</c>.</param>
    /// <param name="transaction">The transaction to write in.</param>
    /// <param name="commandTimeout">
    /// Seconds each command may run. SQL Server's bulk copy takes it for the
    /// whole copy, and has no limit when it is null; PostgreSQL's
    /// <c>COPY</c> takes it for each read and write on the connection; zero
    /// is no limit.
    /// </param>
    /// <param name="keepIdentity">Whether identity values come from the rows, rather than from the database.</param>
    /// <param name="cancellationToken">
    /// Cancels the operation. It then fails like any other failed write: no
    /// rows are kept, except in a transaction without savepoints.
    /// </param>
    /// <exception cref="FormatException">The data breaks the CSV format.</exception>
    /// <exception cref="InvalidOperationException">
    /// A column of the file has no column in the table, or no column is left to write.
    /// </exception>
    /// <exception cref="DataException">
    /// A value cannot be converted to its table column's type. The message
    /// names both columns.
    /// </exception>
    public static async Task<long> BulkInsertAsync(this DbConnection connection, string table, CsvInput rows,
        DbTransaction? transaction = null, int? commandTimeout = null, bool keepIdentity = false,
        CancellationToken cancellationToken = default)
    {
        await using CsvReader reader = await rows.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await BulkInsertAsync(connection, table, reader, transaction, commandTimeout, keepIdentity, cancellationToken)
            .ConfigureAwait(false);
    }
}
