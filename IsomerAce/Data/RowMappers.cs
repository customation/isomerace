using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using static IsomerAce.Data.ColumnShapes;

namespace IsomerAce.Data;

/// <summary>
/// The compiled mappers for <typeparamref name="T"/>, one per result shape
/// (column names and types, in order) and source: rows, a reader class, or
/// any record through the interface.
/// A lookup compares the source's columns with each known shape; it allocates
/// nothing and takes no lock. A type is normally read from a handful of shapes.
/// </summary>
internal static class RowMappers<T>
{
    /// <summary>
    /// A compiled mapper for the columns from Start on. SourceType is the
    /// reader class it was compiled against; null for rows and for records
    /// read through the interface.
    /// </summary>
    private sealed class Entry<TSource>(
        Type? sourceType, int start, Column[] columns, Func<Func<TSource, T>> compileMap,
        Func<Action<TSource, T>> compileFill, Func<CompiledFold<TSource, T>?> compileFold)
    {
        /// <summary>Stands for "this shape does not fold", so that the answer is one field, read once.</summary>
        private static readonly object NoFold = new();

        private readonly Lock _gate = new();
        private volatile Func<TSource, T>? _map;
        private volatile Action<TSource, T>? _fill;
        private volatile object? _fold;

        public Type? SourceType { get; } = sourceType;

        public int Start { get; } = start;

        public Column[] Columns { get; } = columns;

        /// <summary>
        /// Makes a <typeparamref name="T"/>. Compiled when first asked for, as
        /// filling is: a target that cannot be built can still be filled.
        /// </summary>
        public Func<TSource, T> Map => _map ?? MakeMap();

        /// <summary>Sets the members of an existing object; compiled when first asked for.</summary>
        public Action<TSource, T> Fill => _fill ?? MakeFill();

        /// <summary>
        /// Folds many rows of this shape into fewer objects; null when
        /// <typeparamref name="T"/> collects nothing from it, as for most shapes.
        /// </summary>
        public CompiledFold<TSource, T>? Fold
            => CouldFold ? (_fold ?? MakeFold()) as CompiledFold<TSource, T> : null;

        private Func<TSource, T> MakeMap()
        {
            lock (_gate)
            {
                return _map ??= compileMap();
            }
        }

        private Action<TSource, T> MakeFill()
        {
            lock (_gate)
            {
                return _fill ??= compileFill();
            }
        }

        private object MakeFold()
        {
            lock (_gate)
            {
                return _fold ??= compileFold() ?? NoFold;
            }
        }
    }

    /// <summary>
    /// Whether <typeparamref name="T"/> has a collection member at all that
    /// rows could be collected into. Most classes have none, and then no
    /// shape is ever asked whether it folds.
    /// </summary>
    internal static readonly bool CouldFold = !typeof(T).IsValueType && TargetBinding.Collections(typeof(T)).Count > 0;

    /// <summary>Whether the rows of the reader's current result are folded: several rows, one <typeparamref name="T"/>.</summary>
    public static bool Folds(DbDataReader reader) => CouldFold && Find(reader, 0, reader.FieldCount).Fold != null;

    /// <summary>Whether the rows of <paramref name="table"/> are folded.</summary>
    public static bool Folds(DataTable table) => CouldFold && Find(table).Fold != null;

    private static readonly Lock Gate = new();
    private static volatile Entry<DbDataReader>[] _readers = [];
    private static volatile Entry<DataRow>[] _rows = [];
    private static volatile Entry<IDataRecord>[] _records = [];

    /// <summary>The mapper for all the columns of the reader's current result.</summary>
    public static Func<DbDataReader, T> For(DbDataReader reader) => For(reader, 0, reader.FieldCount);

    /// <summary>The mapper that reads only <paramref name="length"/> columns from <paramref name="start"/> on.</summary>
    public static Func<DbDataReader, T> For(DbDataReader reader, int start, int length) => Find(reader, start, length).Map;

    /// <summary>Sets the members of <paramref name="target"/> from the row <paramref name="reader"/> is on.</summary>
    public static void Fill(DbDataReader reader, T target) => Find(reader, 0, reader.FieldCount).Fill(reader, target);

    /// <summary>As <see cref="Fill(DbDataReader, T)"/> for any record.</summary>
    public static void Fill(IDataRecord record, T target)
    {
        if (record is DbDataReader reader)
        {
            Fill(reader, target);
        }
        else
        {
            FindRecord(record).Fill(record, target);
        }
    }

    /// <summary>Sets the members of <paramref name="target"/> from <paramref name="row"/>.</summary>
    public static void Fill(DataRow row, T target) => Find(row.Table).Fill(row, target);

    private static Entry<DbDataReader> Find(DbDataReader reader, int start, int length)
    {
        Type readerType = reader.GetType();

        foreach (Entry<DbDataReader> entry in _readers)
        {
            if (entry.SourceType == readerType && entry.Start == start && entry.Columns.Length == length
                && Matches(entry.Columns, reader, start))
            {
                return entry;
            }
        }

        return Add(reader, readerType, start, length);
    }

    // Adding is apart from finding: what the compile steps hold on to would
    // otherwise be allocated on every lookup, also one that finds.
    private static Entry<DbDataReader> Add(DbDataReader reader, Type readerType, int start, int length)
    {
        Column[] columns = Of(reader, start, length);

        lock (Gate)
        {
            foreach (Entry<DbDataReader> entry in _readers)
            {
                if (entry.SourceType == readerType && entry.Start == start && entry.Columns.AsSpan().SequenceEqual(columns))
                {
                    return entry;
                }
            }

            Func<DbDataReader, T>? whole = DynamicRows.ForReader<T>(columns, start);
            Entry<DbDataReader> added = new(readerType, start, columns,
                () => whole ?? PlanEmitter.Create<DbDataReader, T>(new ReaderSource(readerType, columns, start), MapOptions.None).Map,
                () => whole != null
                    ? throw NotFilledByMember()
                    : PlanEmitter.Fill<DbDataReader, T>(new ReaderSource(readerType, columns, start), MapOptions.None),
                () => whole != null
                    ? null
                    : PlanEmitter.Fold<DbDataReader, T>(new ReaderSource(readerType, columns, start), MapOptions.None));
            _readers = ShapeCache.Add(_readers, added);
            return added;
        }
    }

    /// <summary>
    /// The mapper for a record that is read through <see cref="IDataRecord"/>:
    /// the general one, for a reader or a single record that is not a
    /// <see cref="DbDataReader"/>.
    /// </summary>
    public static Func<IDataRecord, T> ForRecord(IDataRecord record) => FindRecord(record).Map;

    private static Entry<IDataRecord> FindRecord(IDataRecord record)
    {
        foreach (Entry<IDataRecord> entry in _records)
        {
            if (entry.Columns.Length == record.FieldCount && Matches(entry.Columns, record))
            {
                return entry;
            }
        }

        return Add(record);
    }

    private static Entry<IDataRecord> Add(IDataRecord record)
    {
        Column[] columns = Of(record);

        lock (Gate)
        {
            foreach (Entry<IDataRecord> entry in _records)
            {
                if (entry.Columns.AsSpan().SequenceEqual(columns))
                {
                    return entry;
                }
            }

            Func<IDataRecord, T>? whole = DynamicRows.ForRecord<T>(columns);
            Entry<IDataRecord> added = new(null, 0, columns,
                () => whole ?? PlanEmitter.Create<IDataRecord, T>(new RecordSource(columns, 0), MapOptions.None).Map,
                () => whole != null
                    ? throw NotFilledByMember()
                    : PlanEmitter.Fill<IDataRecord, T>(new RecordSource(columns, 0), MapOptions.None),
                () => whole != null
                    ? null
                    : PlanEmitter.Fold<IDataRecord, T>(new RecordSource(columns, 0), MapOptions.None));
            _records = ShapeCache.Add(_records, added);
            return added;
        }
    }

    public static Func<DataRow, T> For(DataTable table) => Find(table).Map;

    private static Entry<DataRow> Find(DataTable table)
    {
        DataColumnCollection tableColumns = table.Columns;

        foreach (Entry<DataRow> entry in _rows)
        {
            if (Matches(entry.Columns, tableColumns))
            {
                return entry;
            }
        }

        return Add(tableColumns);
    }

    private static Entry<DataRow> Add(DataColumnCollection tableColumns)
    {
        Column[] columns = Of(tableColumns);

        lock (Gate)
        {
            foreach (Entry<DataRow> entry in _rows)
            {
                if (entry.Columns.AsSpan().SequenceEqual(columns))
                {
                    return entry;
                }
            }

            Func<DataRow, T>? whole = DynamicRows.ForRow<T>(columns);
            Entry<DataRow> added = new(null, 0, columns,
                () => whole ?? PlanEmitter.Create<DataRow, T>(new DataRowSource(columns), MapOptions.None).Map,
                () => whole != null
                    ? throw NotFilledByMember()
                    : PlanEmitter.Fill<DataRow, T>(new DataRowSource(columns), MapOptions.None),
                () => whole != null
                    ? null
                    : PlanEmitter.Fold<DataRow, T>(new DataRowSource(columns), MapOptions.None));
            _rows = ShapeCache.Add(_rows, added);
            return added;
        }
    }

    /// <summary>
    /// One <typeparamref name="T"/> per remaining row of <paramref name="reader"/>;
    /// or, where <typeparamref name="T"/> collects from these rows, one per key.
    /// </summary>
    public static List<T> MapAll(DbDataReader reader)
    {
        Entry<DbDataReader> entry = Find(reader, 0, reader.FieldCount);

        if (entry.Fold is { } fold)
        {
            object[] state = fold.Begin();
            Action<DbDataReader, object[]> step = fold.Step;

            while (reader.Read())
            {
                step(reader, state);
            }

            return CompiledFold<DbDataReader, T>.Results(state);
        }

        Func<DbDataReader, T> map = entry.Map;
        List<T> list = [];

        while (reader.Read())
        {
            list.Add(map(reader));
        }

        return list;
    }

    /// <summary>
    /// The objects of the remaining rows of <paramref name="reader"/>, handed out as the rows are
    /// read: see <see cref="Streams.Each"/>. The reader is read, not closed.
    /// </summary>
    public static IEnumerable<T> Stream(DbDataReader reader)
    {
        Entry<DbDataReader> entry = Find(reader, 0, reader.FieldCount);
        return entry.Fold is { } fold ? Streams.Each(Rows(reader), null, fold) : Streams.Each(Rows(reader), entry.Map, null);
    }

    /// <summary>As <see cref="Stream(DbDataReader)"/> for any reader, read through the interface.</summary>
    public static IEnumerable<T> Stream(IDataReader reader)
    {
        if (reader is DbDataReader dbReader)
        {
            return Stream(dbReader);
        }

        Entry<IDataRecord> entry = FindRecord(reader);
        return entry.Fold is { } fold ? Streams.Each(Rows(reader), null, fold) : Streams.Each(Rows(reader), entry.Map, null);
    }

    /// <summary>As <see cref="Stream(DbDataReader)"/>, awaiting each read.</summary>
    public static IAsyncEnumerable<T> StreamAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        Entry<DbDataReader> entry = Find(reader, 0, reader.FieldCount);
        return entry.Fold is { } fold
            ? Streams.EachAsync(RowsAsync(reader, cancellationToken), null, fold, null, cancellationToken)
            : Streams.EachAsync(RowsAsync(reader, cancellationToken), entry.Map, null, null, cancellationToken);
    }

    /// <summary>The reader once for each remaining row, on that row.</summary>
    private static IEnumerable<TReader> Rows<TReader>(TReader reader) where TReader : IDataReader
    {
        while (reader.Read())
        {
            yield return reader;
        }
    }

    /// <summary>As <see cref="Rows"/>, awaiting each read.</summary>
    private static async IAsyncEnumerable<DbDataReader> RowsAsync(DbDataReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return reader;
        }
    }

    /// <summary>
    /// As <see cref="MapAll(DbDataReader)"/> for any reader. A
    /// <see cref="DbDataReader"/> gets the mapper tuned to its class; any
    /// other reader is read through the interface, with the same results.
    /// </summary>
    public static List<T> MapAll(IDataReader reader)
    {
        if (reader is DbDataReader dbReader)
        {
            return MapAll(dbReader);
        }

        Entry<IDataRecord> entry = FindRecord(reader);

        if (entry.Fold is { } fold)
        {
            object[] state = fold.Begin();
            Action<IDataRecord, object[]> step = fold.Step;

            while (reader.Read())
            {
                step(reader, state);
            }

            return CompiledFold<IDataRecord, T>.Results(state);
        }

        Func<IDataRecord, T> map = entry.Map;
        List<T> list = [];

        while (reader.Read())
        {
            list.Add(map(reader));
        }

        return list;
    }

    public static async Task<List<T>> MapAllAsync(DbDataReader reader, CancellationToken cancellationToken)
    {
        Entry<DbDataReader> entry = Find(reader, 0, reader.FieldCount);

        if (entry.Fold is { } fold)
        {
            object[] state = fold.Begin();
            Action<DbDataReader, object[]> step = fold.Step;

            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                step(reader, state);
            }

            return CompiledFold<DbDataReader, T>.Results(state);
        }

        Func<DbDataReader, T> map = entry.Map;
        List<T> list = [];

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(map(reader));
        }

        return list;
    }

    /// <summary>One <typeparamref name="T"/> per row of <paramref name="table"/>, or per key where rows are folded.</summary>
    public static List<T> MapAll(DataTable table)
    {
        Entry<DataRow> entry = Find(table);

        if (entry.Fold is { } fold)
        {
            object[] state = fold.Begin();
            Action<DataRow, object[]> step = fold.Step;

            foreach (DataRow row in table.Rows)
            {
                step(row, state);
            }

            return CompiledFold<DataRow, T>.Results(state);
        }

        Func<DataRow, T> map = entry.Map;
        List<T> list = new(table.Rows.Count);

        foreach (DataRow row in table.Rows)
        {
            list.Add(map(row));
        }

        return list;
    }

    /// <summary>
    /// As <see cref="MapAll(DataTable)"/> for rows in any collection. Rows of
    /// one table that come together are folded together; a row of another
    /// table starts anew.
    /// </summary>
    public static List<T> MapAll(IEnumerable<DataRow> rows)
    {
        List<T> list = [];
        DataTable? table = null;
        Func<DataRow, T>? map = null;
        CompiledFold<DataRow, T>? fold = null;
        object[]? state = null;

        foreach (DataRow row in rows)
        {
            if (!ReferenceEquals(row.Table, table))
            {
                if (state != null)
                {
                    list.AddRange(CompiledFold<DataRow, T>.Results(state));
                }

                table = row.Table;
                Entry<DataRow> entry = Find(table);
                fold = entry.Fold;
                state = fold?.Begin();
                map = fold == null ? entry.Map : null;
            }

            if (fold != null)
            {
                fold.Step(row, state!);
            }
            else
            {
                list.Add(map!(row));
            }
        }

        if (state != null)
        {
            list.AddRange(CompiledFold<DataRow, T>.Results(state));
        }

        return list;
    }

    /// <summary>
    /// As <see cref="MapAll(IEnumerable{DataRow})"/>, handing the objects out as the rows pass (see
    /// <see cref="Streams.Each"/>): the rows of one table that come together are folded together, and a
    /// row of another table begins anew. The rows are read, not changed.
    /// </summary>
    public static IEnumerable<T> Stream(IEnumerable<DataRow> rows)
    {
        using IEnumerator<DataRow> each = rows.GetEnumerator();
        TableRuns runs = new(each);

        while (runs.Next() is DataTable table)
        {
            Entry<DataRow> entry = Find(table);
            IEnumerable<T> run = entry.Fold is { } fold ? Streams.Each(runs.Rows(table), null, fold) : Streams.Each(runs.Rows(table), entry.Map, null);

            foreach (T item in run)
            {
                yield return item;
            }
        }
    }

    /// <summary>The rows of a sequence in runs of one table each.</summary>
    private sealed class TableRuns(IEnumerator<DataRow> each)
    {
        private bool _started;
        private bool _more;

        /// <summary>The table of the next run, or null when the rows have ended.</summary>
        public DataTable? Next()
        {
            if (!_started)
            {
                _started = true;
                _more = each.MoveNext();
            }

            return _more ? each.Current.Table : null;
        }

        /// <summary>The rows of the run of <paramref name="table"/>, which begins with the current row.</summary>
        public IEnumerable<DataRow> Rows(DataTable table)
        {
            do
            {
                yield return each.Current;
                _more = each.MoveNext();
            }
            while (_more && ReferenceEquals(each.Current.Table, table));
        }
    }

    /// <summary>A dictionary or dynamic target takes every column as it comes; it has no members to set.</summary>
    private static InvalidOperationException NotFilledByMember()
        => new($"An existing {typeof(T).Name} cannot be filled from a row: it takes a row's columns as a whole.");
}
