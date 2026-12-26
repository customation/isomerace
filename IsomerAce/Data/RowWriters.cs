using System.Data;
using System.Data.Common;

namespace IsomerAce.Data;

/// <summary>
/// The compiled methods of one target for rows, tables and readers, one per
/// result shape (column names and types, in order) and source: rows, a reader
/// class, or any record through the interface. Kept in the target, which is
/// what makes the methods.
/// A lookup compares the source's columns with each known shape; it allocates
/// nothing and takes no lock. A target is normally written from a handful of shapes.
/// </summary>
internal sealed class RowWriters<TWriter, TName>(WriteTable<TWriter, TName> table)
{
    /// <summary>
    /// The method for one shape, and what it writes. SourceType is the reader
    /// class it was compiled against; null for rows and for records read
    /// through the interface.
    /// </summary>
    private sealed class Entry<TBase>(Type? sourceType, Column[] columns, Action<TBase, TWriter, int> write, WritePlan plan)
    {
        public Type? SourceType { get; } = sourceType;

        public Column[] Columns { get; } = columns;

        /// <summary>Writes a row that is inside as many objects, collections and dictionaries as the last argument says.</summary>
        public Action<TBase, TWriter, int> Write { get; } = write;

        /// <summary>The method with the form of it that starts a write: what a caller is given for a loop of its own.</summary>
        public WriteStart<TBase, TWriter> Start { get; } = new(write);

        public WritePlan Plan { get; } = plan;
    }

    private readonly Lock _gate = new();
    private volatile Entry<DbDataReader>[] _readers = [];
    private volatile Entry<DataRow>[] _rows = [];
    private volatile Entry<IDataRecord>[] _records = [];

    /// <summary>What this target keeps for rows, tables and readers.</summary>
    public static RowWriters<TWriter, TName> Of(WriteTable<TWriter, TName> table)
        => table.State(made => new RowWriters<TWriter, TName>(made));

    /// <summary>Writes the row <paramref name="reader"/> is on, at <paramref name="depth"/>.</summary>
    public void Write(DbDataReader? reader, TWriter writer, int depth)
    {
        if (reader is null)
        {
            table.WriteNullElement(writer);
            return;
        }

        Find(reader).Write(reader, writer, depth);
    }

    /// <summary>Writes a record at <paramref name="depth"/>: the row a reader is on, or a record that is not a reader.</summary>
    public void Write(IDataRecord? record, TWriter writer, int depth)
    {
        if (record is DbDataReader reader)
        {
            Find(reader).Write(reader, writer, depth);
        }
        else if (record is null)
        {
            table.WriteNullElement(writer);
        }
        else
        {
            FindRecord(record).Write(record, writer, depth);
        }
    }

    /// <summary>Writes a row at <paramref name="depth"/>.</summary>
    public void Write(DataRow? row, TWriter writer, int depth)
    {
        if (row is null)
        {
            table.WriteNullElement(writer);
            return;
        }

        Find(row.Table).Write(row, writer, depth);
    }

    /// <summary>Writes every remaining row of <paramref name="reader"/>, each at depth 0; how many there were.</summary>
    public long WriteAll(DbDataReader reader, TWriter writer)
    {
        Entry<DbDataReader> entry = Find(reader);
        table.BeginItems(writer);
        long count = 0;

        while (reader.Read())
        {
            entry.Write(reader, writer, 0);
            count++;
        }

        table.EndItems(writer);
        return count;
    }

    /// <summary>
    /// As <see cref="WriteAll(DbDataReader, TWriter)"/> for any reader. A
    /// <see cref="DbDataReader"/> gets the method tuned to its class; any
    /// other reader is read through the interface, with the same results.
    /// </summary>
    public long WriteAll(IDataReader reader, TWriter writer)
    {
        if (reader is DbDataReader dbReader)
        {
            return WriteAll(dbReader, writer);
        }

        Entry<IDataRecord> entry = FindRecord(reader);
        table.BeginItems(writer);
        long count = 0;

        while (reader.Read())
        {
            entry.Write(reader, writer, 0);
            count++;
        }

        table.EndItems(writer);
        return count;
    }

    /// <summary>Writes every row of <paramref name="source"/>, each at depth 0; how many there were.</summary>
    public long WriteAll(DataTable source, TWriter writer)
    {
        Entry<DataRow> entry = Find(source);
        table.BeginItems(writer);

        foreach (DataRow row in source.Rows)
        {
            entry.Write(row, writer, 0);
        }

        table.EndItems(writer);
        return source.Rows.Count;
    }

    /// <summary>Writes every row of a table's own collection of rows; how many there were.</summary>
    public long WriteAll(DataRowCollection rows, TWriter writer)
    {
        if (rows.Count == 0)
        {
            table.BeginItems(writer);
            table.EndItems(writer);
            return 0;
        }

        return WriteAll(rows[0].Table, writer);
    }

    /// <summary>As <see cref="WriteAll(DbDataReader, TWriter)"/>, reading without blocking, with <paramref name="written"/> after each row.</summary>
    public async Task<long> WriteAllAsync(DbDataReader reader, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written,
        CancellationToken cancellationToken)
    {
        Entry<DbDataReader> entry = Find(reader);
        table.BeginItems(writer);
        long count = 0;

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            entry.Write(reader, writer, 0);
            count++;
            await written(writer, cancellationToken).ConfigureAwait(false);
        }

        table.EndItems(writer);
        return count;
    }

    /// <summary>
    /// As <see cref="WriteAll(IDataReader, TWriter)"/>, with <paramref name="written"/> after each row: a
    /// <see cref="DbDataReader"/> is read without blocking, and any other as it can be.
    /// </summary>
    public Task<long> WriteAllAsync(IDataReader reader, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written,
        CancellationToken cancellationToken)
        => reader is DbDataReader dbReader
            ? WriteAllAsync(dbReader, writer, written, cancellationToken)
            : table.Target.WriteItemsAsync(Streams.Async(Rows(reader), cancellationToken), writer, FindRecord(reader).Write, written, cancellationToken);

    /// <summary>The reader itself, on each of its remaining rows.</summary>
    private static IEnumerable<IDataRecord> Rows(IDataReader reader)
    {
        while (reader.Read())
        {
            yield return reader;
        }
    }

    /// <summary>As <see cref="WriteAll(DataTable, TWriter)"/>, with <paramref name="written"/> after each row.</summary>
    public Task<long> WriteAllAsync(DataTable source, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written,
        CancellationToken cancellationToken)
        => WriteAllAsync(source.Rows, writer, Find(source).Write, written, cancellationToken);

    /// <summary>As <see cref="WriteAll(DataRowCollection, TWriter)"/>, with <paramref name="written"/> after each row.</summary>
    public Task<long> WriteAllAsync(DataRowCollection rows, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written,
        CancellationToken cancellationToken)
        => WriteAllAsync(rows, writer, rows.Count == 0 ? null : Find(rows[0].Table).Write, written, cancellationToken);

    private Task<long> WriteAllAsync(DataRowCollection rows, TWriter writer, Action<DataRow, TWriter, int>? write,
        Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken)
        => table.Target.WriteItemsAsync(Streams.Async(rows.Cast<DataRow>(), cancellationToken), writer, write, written, cancellationToken);

    /// <summary>
    /// The method that writes rows, remembering the table of the last one: rows
    /// in a sequence mostly come from one table.
    /// </summary>
    public Action<DataRow, TWriter, int> RowSession()
    {
        DataTable? last = null;
        Action<DataRow, TWriter, int>? write = null;

        return (row, writer, depth) =>
        {
            if (row is null)
            {
                table.WriteNullElement(writer);
                return;
            }

            if (!ReferenceEquals(row.Table, last))
            {
                last = row.Table;
                write = Find(last).Write;
            }

            write!(row, writer, depth);
        };
    }

    /// <summary>The method for the result the reader is on, looked up once.</summary>
    public WriteStart<DbDataReader, TWriter> ReaderFor(DbDataReader reader) => Find(reader).Start;

    /// <summary>The method for a record that is not a reader, looked up once.</summary>
    public WriteStart<IDataRecord, TWriter> RecordFor(IDataRecord record) => FindRecord(record).Start;

    /// <summary>The method for the rows of <paramref name="source"/>, looked up once.</summary>
    public WriteStart<DataRow, TWriter> RowFor(DataTable source) => Find(source).Start;

    /// <summary>What is written for the result the reader is on.</summary>
    public WritePlan PlanOf(DbDataReader reader) => Find(reader).Plan;

    /// <summary>What is written for a record: as for a reader if it is one.</summary>
    public WritePlan PlanOf(IDataRecord record) => record is DbDataReader reader ? Find(reader).Plan : FindRecord(record).Plan;

    /// <summary>What is written for a row of <paramref name="source"/>.</summary>
    public WritePlan PlanOf(DataTable source) => Find(source).Plan;

    private Entry<DbDataReader> Find(DbDataReader reader)
    {
        Type readerType = reader.GetType();
        int length = reader.FieldCount;

        foreach (Entry<DbDataReader> entry in _readers)
        {
            if (entry.SourceType == readerType && entry.Columns.Length == length && ColumnShapes.Matches(entry.Columns, reader, 0))
            {
                return entry;
            }
        }

        return Add(reader, readerType, length);
    }

    // Adding is apart from finding: what the compile step holds on to would
    // otherwise be allocated on every lookup, also one that finds.
    private Entry<DbDataReader> Add(DbDataReader reader, Type readerType, int length)
    {
        Column[] columns = ColumnShapes.Of(reader, 0, length);

        lock (_gate)
        {
            foreach (Entry<DbDataReader> entry in _readers)
            {
                if (entry.SourceType == readerType && entry.Columns.AsSpan().SequenceEqual(columns))
                {
                    return entry;
                }
            }

            Entry<DbDataReader> added = Compile<DbDataReader>(readerType, columns, () => new ReaderSource(readerType, columns, 0));
            _readers = ShapeCache.Add(_readers, added);
            return added;
        }
    }

    private Entry<IDataRecord> FindRecord(IDataRecord record)
    {
        int length = record.FieldCount;

        foreach (Entry<IDataRecord> entry in _records)
        {
            if (entry.Columns.Length == length && ColumnShapes.Matches(entry.Columns, record))
            {
                return entry;
            }
        }

        return AddRecord(record);
    }

    private Entry<IDataRecord> AddRecord(IDataRecord record)
    {
        Column[] columns = ColumnShapes.Of(record);

        lock (_gate)
        {
            foreach (Entry<IDataRecord> entry in _records)
            {
                if (entry.Columns.AsSpan().SequenceEqual(columns))
                {
                    return entry;
                }
            }

            Entry<IDataRecord> added = Compile<IDataRecord>(null, columns, () => new RecordSource(columns, 0));
            _records = ShapeCache.Add(_records, added);
            return added;
        }
    }

    private Entry<DataRow> Find(DataTable source)
    {
        DataColumnCollection tableColumns = source.Columns;

        foreach (Entry<DataRow> entry in _rows)
        {
            if (ColumnShapes.Matches(entry.Columns, tableColumns))
            {
                return entry;
            }
        }

        return Add(source);
    }

    private Entry<DataRow> Add(DataTable source)
    {
        Column[] columns = ColumnShapes.Of(source.Columns);

        lock (_gate)
        {
            foreach (Entry<DataRow> entry in _rows)
            {
                if (entry.Columns.AsSpan().SequenceEqual(columns))
                {
                    return entry;
                }
            }

            Entry<DataRow> added = Compile<DataRow>(null, columns, () => new DataRowSource(columns));
            _rows = ShapeCache.Add(_rows, added);
            return added;
        }
    }

    /// <summary>
    /// The method for one shape. It is made by a table of its own, in which
    /// the item type is read through the source for these columns.
    /// </summary>
    private Entry<TBase> Compile<TBase>(Type? sourceType, Column[] columns, Func<MapSource> source)
    {
        WriteTable<TWriter, TName> shape = new(table.Target, (typeof(TBase), source));
        WriterMethod<Action<TBase, TWriter, int>> method = (WriterMethod<Action<TBase, TWriter, int>>)shape.Method(typeof(TBase), named: false);
        return new Entry<TBase>(sourceType, columns, method.Method!, method.Plan!);
    }
}
