using System.Data.Common;

namespace IsomerAce.Data;

/// <summary>
/// Writes rows to MySQL with insert statements of many rows each. The library
/// references no provider: the statements go through <see cref="DbCommand"/>,
/// so any provider will do whose connection class has MySql in its name.
/// </summary>
/// <remarks>
/// <para>
/// <c>LOAD DATA</c> is not used: servers refuse it from a client unless
/// <c>local_infile</c> is on, and it is off by default. An insert of many rows
/// saves what an insert per row spends its time on, the round trip.
/// </para>
/// <para>
/// The statements are prepared, so the values travel as they are and not as
/// text in the statement. The rows in one are always a power of two: a table
/// is then written with a handful of statements whatever the number of rows
/// and the size of their values, which matters because a provider may keep
/// each one prepared for as long as the connection is open. The rows left at
/// the end go in the largest statements they fill, ten at most.
/// </para>
/// <para>
/// All the statements run in one transaction, which <see cref="BulkPlan"/> sees to.
/// </para>
/// </remarks>
internal static class BulkMySql
{
    /// <summary>
    /// The most rows in a statement. Past some hundreds the round trip is a
    /// small part of the time, and more rows gain nothing.
    /// </summary>
    private const int MaxRows = 1_024;

    /// <summary>
    /// The most parameters in a statement: a quarter of the 65,535 that the
    /// protocol has room for. With so many, each value takes longer.
    /// </summary>
    private const int MaxParameters = 16_384;

    /// <summary>
    /// The most that the values of a statement of several rows add up to, in
    /// characters and bytes. A character takes at most three bytes on the way,
    /// so the statement stays below one megabyte, and well under what the
    /// server's <c>max_allowed_packet</c> is by default. A larger row goes alone.
    /// </summary>
    private const int MaxSize = 256 * 1_024;

    public static long Write(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout)
    {
        using Statements statements = new(connection, table, columns, transaction, commandTimeout);
        Batch batch = new(columns);
        long rows = 0;

        while (source.Read())
        {
            batch.Add(source);
            rows++;

            while (batch.Due is int due and > 0)
            {
                Send(due);
            }
        }

        while (batch.Rows > 0)
        {
            Send(PowerOfTwo(batch.Rows));
        }

        return rows;

        void Send(int count)
        {
            if (!statements.Find(count, out Statement statement))
            {
                BulkStatements.Prepare(statement.Command);
            }

            batch.MoveTo(statement);
            statement.Command.ExecuteNonQuery();
        }
    }

    public static async Task<long> WriteAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, CancellationToken cancellationToken)
    {
        using Statements statements = new(connection, table, columns, transaction, commandTimeout);
        Batch batch = new(columns);
        long rows = 0;

        while (await source.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            batch.Add(source);
            rows++;

            while (batch.Due is int due and > 0)
            {
                await SendAsync(due).ConfigureAwait(false);
            }
        }

        while (batch.Rows > 0)
        {
            await SendAsync(PowerOfTwo(batch.Rows)).ConfigureAwait(false);
        }

        return rows;

        async Task SendAsync(int count)
        {
            if (!statements.Find(count, out Statement statement))
            {
                await BulkStatements.PrepareAsync(statement.Command, cancellationToken).ConfigureAwait(false);
            }

            batch.MoveTo(statement);
            await statement.Command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The statement that describes a table's columns, for
    /// <see cref="Describe"/>. The information schema does not have temporary
    /// tables; this statement does. Of a view's columns it says neither that
    /// the database numbers them nor that it computes them.
    /// </summary>
    public static string CatalogQuery(string table) => $"show columns from {table}";

    /// <summary>
    /// The column on the current row of <see cref="CatalogQuery"/>: whether the
    /// database numbers it, and whether it computes it. The server says so in
    /// words (<c>auto_increment</c>, <c>STORED GENERATED</c>); a column with an
    /// expression for its default is <c>DEFAULT_GENERATED</c>, and is neither.
    /// </summary>
    public static (string Name, bool Generated, bool Computed) Describe(DbDataReader catalog)
    {
        int extra = catalog.GetOrdinal("Extra");
        string words = catalog.IsDBNull(extra) ? "" : catalog.GetString(extra);

        return (catalog.GetString(catalog.GetOrdinal("Field")),
            words.Contains("auto_increment", StringComparison.OrdinalIgnoreCase),
            words.Contains(" generated", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The column for a source whose values this database takes in another
    /// form than the type its provider reports for the column, or null.
    /// </summary>
    /// <remarks>
    /// A <c>tinyint(1)</c> is reported as <see cref="bool"/> and holds any
    /// number of a signed byte: a number is written as it is, where a
    /// <see cref="bool"/> would make it one. A <see cref="DateTimeOffset"/>
    /// is written as its time in UTC, of no kind: a provider can be set to
    /// refuse a <see cref="DateTime"/> of the kind UTC, which is meant for a
    /// caller's clock times and not for these.
    /// </remarks>
    public static BulkColumn? Create(string table, TableColumn destination, DbDataReader source, int ordinal)
    {
        Type reported = source.GetFieldType(ordinal);
        Type type = Nullable.GetUnderlyingType(reported) ?? reported;

        if (destination.Type == typeof(bool) && !destination.DataTypeName.StartsWith("bit", StringComparison.OrdinalIgnoreCase))
        {
            return IsNumber(type) ? BulkPlan.ConvertedValue<sbyte>(table, destination, source, ordinal)
                : type == typeof(object) ? Column<sbyte>(reader => reader.IsDBNull(ordinal) ? null : Tiny(reader.GetValue(ordinal)))
                : null;
        }

        if (destination.Type == typeof(DateTime) && type == typeof(DateTimeOffset) && !Conversions.HasCustom(type, typeof(DateTime)))
        {
            Func<DbDataReader, DateTimeOffset?> read = RowMappers<DateTimeOffset?>.For(source, ordinal, 1);
            return Column<DateTime>(reader => read(reader) is DateTimeOffset moment ? DateTime.SpecifyKind(moment.UtcDateTime, DateTimeKind.Unspecified) : null);
        }

        return null;

        BulkColumn Column<T>(Func<DbDataReader, T?> value) where T : struct
            => new ValueBulkColumn<T>(destination.Name, destination.DataTypeName, ordinal, table, source.GetName(ordinal), reported, value);
    }

    /// <summary>What a value whose type is known only at run time is in a <c>tinyint(1)</c>.</summary>
    private static sbyte Tiny(object value)
        => IsNumber(value.GetType()) ? Conversions.Unbox<sbyte>(value) : Conversions.Unbox<bool>(value) ? (sbyte)1 : (sbyte)0;

    /// <summary>Whether a type is a number or an enum, and the caller has not said what <see cref="bool"/> it makes.</summary>
    private static bool IsNumber(Type type)
        => Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal && !Conversions.HasCustom(type, typeof(bool));

    /// <summary>The largest power of two that is not over <paramref name="count"/>, which is at least one.</summary>
    private static int PowerOfTwo(int count)
    {
        int power = 1;

        while (power <= count / 2)
        {
            power *= 2;
        }

        return power;
    }

    /// <summary>The values of the rows that have been read and are not written yet.</summary>
    private sealed class Batch(BulkColumn[] columns)
    {
        private readonly int _capacity = PowerOfTwo(Math.Max(1, Math.Min(MaxRows, MaxParameters / columns.Length)));

        /// <summary>Row after row, a value per column.</summary>
        private readonly List<object> _values = [];

        /// <summary>The size of each row.</summary>
        private readonly List<long> _sizes = [];
        private long _size;

        public int Rows => _sizes.Count;

        /// <summary>
        /// The rows to write before another is read: as many as a statement
        /// takes, or, when the latest row made them too large for one, most of
        /// those before it. Zero while there is room.
        /// </summary>
        public int Due
            => _size > MaxSize && Rows > 1 ? PowerOfTwo(Rows - 1)
                : Rows == _capacity ? _capacity
                : 0;

        /// <summary>Reads the source's current row, each value converted to its column's type.</summary>
        public void Add(DbDataReader source)
        {
            long size = 0;

            foreach (BulkColumn column in columns)
            {
                object value = column.Boxed(source);
                size += Size(value);
                _values.Add(value);
            }

            _sizes.Add(size);
            _size += size;
        }

        /// <summary>Gives the first rows to a statement, as many as it takes, and lets go of them.</summary>
        public void MoveTo(Statement statement)
        {
            DbParameter[] parameters = statement.Parameters;

            for (int i = 0; i < parameters.Length; i++)
            {
                BulkStatements.SetValue(parameters[i], _values[i]);
            }

            int rows = parameters.Length / columns.Length;

            for (int i = 0; i < rows; i++)
            {
                _size -= _sizes[i];
            }

            _values.RemoveRange(0, parameters.Length);
            _sizes.RemoveRange(0, rows);
        }

        /// <summary>What a value counts for in <see cref="MaxSize"/>.</summary>
        private static int Size(object value) => value switch
        {
            string text => text.Length,
            byte[] bytes => bytes.Length,
            _ => 8,
        };
    }

    /// <summary>An insert of a number of rows, and its parameters, row after row.</summary>
    private sealed record Statement(DbCommand Command, DbParameter[] Parameters);

    /// <summary>The statements of one write, by the number of rows in them, each made when it is first needed.</summary>
    private sealed class Statements(DbConnection connection, string table, BulkColumn[] columns,
        DbTransaction? transaction, int? commandTimeout) : IDisposable
    {
        private readonly Dictionary<int, Statement> _made = [];

        /// <summary>The statement for <paramref name="rows"/> rows. False when it is just made, and not prepared.</summary>
        public bool Find(int rows, out Statement statement)
        {
            if (_made.TryGetValue(rows, out Statement? made))
            {
                statement = made;
                return true;
            }

            DbCommand command = BulkStatements.Command(connection, table, columns, rows, transaction, commandTimeout);
            statement = new Statement(command, BulkStatements.Parameters(command, columns, rows));
            _made.Add(rows, statement);
            return false;
        }

        public void Dispose()
        {
            foreach (Statement statement in _made.Values)
            {
                statement.Command.Dispose();
            }
        }
    }
}
