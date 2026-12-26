using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace IsomerAce.Data;

/// <summary>
/// Makes rows, tables and readers usable through <see cref="Mapper{TTarget}"/>.
/// Their shape is their columns, which <see cref="RowMappers{T}"/> looks up.
/// </summary>
internal static class RowSourceKinds
{
    // The engine does not know this layer, so the layer announces itself when the library loads.
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        SourceKinds.Add(new RowKind());
        SourceKinds.Add(new TableKind());
        SourceKinds.Add(new RowCollectionKind());
        SourceKinds.Add(new RecordKind());
        SourceKinds.Add(new RowViewKind());
        SourceKinds.Add(new ViewKind());
    }

    /// <summary>
    /// A function of <typeparamref name="TBase"/> as a function of a source
    /// declared as <typeparamref name="TSource"/>. For a class derived from
    /// the base it is the same delegate. A source declared as something wider
    /// (an interface the base implements) or as a struct gets a cast in between.
    /// </summary>
    private static Func<TSource, TResult> Adapt<TBase, TSource, TResult>(Func<TBase, TResult> function)
        => (object)function as Func<TSource, TResult> ?? WithCast<TBase, TSource, TResult>(function);

    // Apart from Adapt, so that the usual case, which needs no cast, allocates nothing.
    private static Func<TSource, TResult> WithCast<TBase, TSource, TResult>(Func<TBase, TResult> function)
        => source => function((TBase)(object)source!);

    /// <summary>As <see cref="Adapt"/>, for the function that fills an existing target.</summary>
    private static Action<TSource, TTarget> AdaptFill<TBase, TSource, TTarget>(Action<TBase, TTarget> fill)
        => (object)fill as Action<TSource, TTarget> ?? FillWithCast<TBase, TSource, TTarget>(fill);

    private static Action<TSource, TTarget> FillWithCast<TBase, TSource, TTarget>(Action<TBase, TTarget> fill)
        => (source, target) => fill((TBase)(object)source!, target);

    /// <summary>As <see cref="Adapt"/>, for the function that writes one item at a depth.</summary>
    private static Action<TSource, TWriter, int> AdaptWrite<TBase, TSource, TWriter>(Action<TBase, TWriter, int> write)
        => (object)write as Action<TSource, TWriter, int> ?? WriteWithCast<TBase, TSource, TWriter>(write);

    private static Action<TSource, TWriter, int> WriteWithCast<TBase, TSource, TWriter>(Action<TBase, TWriter, int> write)
        => (source, writer, depth) => write((TBase)(object)source!, writer, depth);

    /// <summary>As <see cref="AdaptWrite"/>, for a method that is held with the form of it that starts a write.</summary>
    private static WriteStart<TSource, TWriter> AdaptStart<TBase, TSource, TWriter>(WriteStart<TBase, TWriter> start)
        => (object)start.Method is Action<TSource, TWriter, int> method
            ? new(method, (Action<TSource, TWriter>)(object)start.Top)
            : new(WriteWithCast<TBase, TSource, TWriter>(start.Method));

    /// <summary>As <see cref="Adapt"/>, for the function that writes every item and counts them.</summary>
    private static Func<TSource, TWriter, long> AdaptCount<TBase, TSource, TWriter>(Func<TBase, TWriter, long> write)
        => (object)write as Func<TSource, TWriter, long> ?? ((source, writer) => write((TBase)(object)source!, writer));

    /// <summary>As <see cref="AdaptCount"/>, for the function that has what is written sent on between the items.</summary>
    private static WriteAwaited<TSource, TWriter> AdaptAwaited<TBase, TSource, TWriter>(WriteAwaited<TBase, TWriter> write)
        => (object)write as WriteAwaited<TSource, TWriter>
            ?? ((source, writer, written, cancellationToken) => write((TBase)(object)source!, writer, written, cancellationToken));

    /// <summary>As <see cref="Adapt"/>, for a function that also takes a cancellation token.</summary>
    private static Func<TSource, CancellationToken, TResult> AdaptAsync<TBase, TSource, TResult>(Func<TBase, CancellationToken, TResult> function)
        => (object)function as Func<TSource, CancellationToken, TResult>
            ?? ((source, cancellationToken) => function((TBase)(object)source!, cancellationToken));

    private static InvalidOperationException NoMethodForMany(string name)
        => new($"{name} holds many items. Ask for the method with one of its rows.");

    private sealed class RowKind : SourceKind
    {
        public override string Name => "a DataRow";

        public override bool Handles(Type sourceType) => typeof(DataRow).IsAssignableFrom(sourceType);

        public override Func<TSource, TTarget> One<TSource, TTarget>()
            => Adapt<DataRow, TSource, TTarget>(row => RowMappers<TTarget>.For(row.Table)(row));

        public override Action<TSource, TTarget> Fill<TSource, TTarget>()
            => AdaptFill<DataRow, TSource, TTarget>(RowMappers<TTarget>.Fill);

        /// <summary>Rows in a sequence mostly come from one table: its method is kept while the table stays the same.</summary>
        public override Func<TSource, TTarget> Session<TSource, TTarget>()
        {
            DataTable? table = null;
            Func<DataRow, TTarget>? map = null;

            return Adapt<DataRow, TSource, TTarget>(row =>
            {
                if (!ReferenceEquals(row.Table, table))
                {
                    table = row.Table;
                    map = RowMappers<TTarget>.For(table);
                }

                return map!(row);
            });
        }

        public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample)
            => Adapt<DataRow, TSource, TTarget>(RowMappers<TTarget>.For(((DataRow)(object)sample!).Table));

        public override Action<TSource, TWriter, int>? WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
            => AdaptWrite<DataRow, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).Write);

        /// <summary>Rows in a sequence mostly come from one table: its method is kept while the table stays the same.</summary>
        public override Action<TSource, TWriter, int>? WriteSession<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
            => AdaptWrite<DataRow, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).RowSession());

        public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        {
            WriteStart<DataRow, TWriter> write = RowWriters<TWriter, TName>.Of(table).RowFor(((DataRow)(object)sample!).Table);
            return AdaptStart<DataRow, TSource, TWriter>(write);
        }

        public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => RowWriters<TWriter, TName>.Of(table).PlanOf(((DataRow)(object)sample!).Table);

        // Only a target with a collection member can take several rows into one object.
        public override List<TTarget>? Together<TSource, TTarget>(IEnumerable<TSource> sources)
        {
            if (!RowMappers<TTarget>.CouldFold)
            {
                return null;
            }

            if (sources is IEnumerable<DataRow> rows)
            {
                return RowMappers<TTarget>.MapAll(rows);
            }

            // A sequence that does not say what it holds: only when it holds rows and nothing else.
            return sources.All(source => source is DataRow) ? RowMappers<TTarget>.MapAll(sources.Cast<DataRow>()) : null;
        }

        public override IEnumerable<TTarget>? StreamTogether<TSource, TTarget>(IEnumerable<TSource> sources)
        {
            if (!RowMappers<TTarget>.CouldFold)
            {
                return null;
            }

            if (sources is IEnumerable<DataRow> rows)
            {
                return RowMappers<TTarget>.Stream(rows);
            }

            return sources.All(source => source is DataRow) ? RowMappers<TTarget>.Stream(sources.Cast<DataRow>()) : null;
        }
    }

    private sealed class TableKind : SourceKind
    {
        public override string Name => "a DataTable";

        public override bool Handles(Type sourceType) => typeof(DataTable).IsAssignableFrom(sourceType);

        public override Func<TSource, TTarget>? One<TSource, TTarget>() => null;

        public override Action<TSource, TTarget>? Fill<TSource, TTarget>() => null;

        public override Func<TSource, List<TTarget>> Many<TSource, TTarget>()
            => Adapt<DataTable, TSource, List<TTarget>>(RowMappers<TTarget>.MapAll);

        public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample) => throw NoMethodForMany("A DataTable");

        public override Action<TSource, TWriter, int>? WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => null;

        public override Func<TSource, TWriter, long> WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
            => AdaptCount<DataTable, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).WriteAll);

        public override WriteAwaited<TSource, TWriter> WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
            => AdaptAwaited<DataTable, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).WriteAllAsync);

        public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => throw NoMethodForMany("A DataTable");

        public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => RowWriters<TWriter, TName>.Of(table).PlanOf((DataTable)(object)sample!);
    }

    /// <summary>The <c>Rows</c> of a table.</summary>
    private sealed class RowCollectionKind : SourceKind
    {
        public override string Name => "a DataRowCollection";

        public override bool Handles(Type sourceType) => typeof(DataRowCollection).IsAssignableFrom(sourceType);

        public override Func<TSource, TTarget>? One<TSource, TTarget>() => null;

        public override Action<TSource, TTarget>? Fill<TSource, TTarget>() => null;

        public override Func<TSource, List<TTarget>> Many<TSource, TTarget>()
            => Adapt<DataRowCollection, TSource, List<TTarget>>(rows =>
            {
                List<TTarget> list = new(rows.Count);
                if (rows.Count == 0)
                {
                    return list;
                }

                // The rows of a table's own collection are the table.
                if (RowMappers<TTarget>.Folds(rows[0].Table))
                {
                    return RowMappers<TTarget>.MapAll(rows[0].Table);
                }

                Func<DataRow, TTarget> map = RowMappers<TTarget>.For(rows[0].Table);
                foreach (DataRow row in rows)
                {
                    list.Add(map(row));
                }

                return list;
            });

        public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample) => throw NoMethodForMany("A DataRowCollection");

        public override Action<TSource, TWriter, int>? WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => null;

        public override Func<TSource, TWriter, long> WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
            => AdaptCount<DataRowCollection, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).WriteAll);

        public override WriteAwaited<TSource, TWriter> WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
            => AdaptAwaited<DataRowCollection, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).WriteAllAsync);

        public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => throw NoMethodForMany("A DataRowCollection");

        public override bool HasShape(object source) => ((DataRowCollection)source).Count > 0;

        public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => ((DataRowCollection)(object)sample!) is { Count: > 0 } rows
                ? RowWriters<TWriter, TName>.Of(table).PlanOf(rows[0].Table)
                : throw new InvalidOperationException("A DataRowCollection has no rows, so its columns are not known.");
    }

    /// <summary>A row of a view, which is read and written as the record of its values.</summary>
    private sealed class RowViewKind : SourceKind
    {
        public override string Name => "a DataRowView";

        public override bool Handles(Type sourceType) => typeof(DataRowView).IsAssignableFrom(sourceType);

        public override Func<TSource, TTarget> One<TSource, TTarget>()
            => Adapt<DataRowView, TSource, TTarget>(row =>
            {
                ViewRecord record = new(row);
                return RowMappers<TTarget>.ForRecord(record)(record);
            });

        public override Action<TSource, TTarget> Fill<TSource, TTarget>()
            => AdaptFill<DataRowView, TSource, TTarget>((row, target) => RowMappers<TTarget>.Fill(new ViewRecord(row), target));

        public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample)
        {
            Func<IDataRecord, TTarget> map = RowMappers<TTarget>.ForRecord(new ViewRecord((DataRowView)(object)sample!));
            return Adapt<DataRowView, TSource, TTarget>(row => map(new ViewRecord(row)));
        }

        public override Action<TSource, TWriter, int> WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        {
            RowWriters<TWriter, TName> writers = RowWriters<TWriter, TName>.Of(table);
            return AdaptWrite<DataRowView, TSource, TWriter>((row, writer, depth) => writers.Write(row is null ? null : new ViewRecord(row), writer, depth));
        }

        public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        {
            Action<IDataRecord, TWriter, int> write = RowWriters<TWriter, TName>.Of(table).RecordFor(new ViewRecord((DataRowView)(object)sample!)).Method;
            return AdaptStart<DataRowView, TSource, TWriter>(new((row, writer, depth) => write(new ViewRecord(row), writer, depth)));
        }

        public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => RowWriters<TWriter, TName>.Of(table).PlanOf(new ViewRecord((DataRowView)(object)sample!));
    }

    /// <summary>A view of a table: the rows it shows, in its order.</summary>
    private sealed class ViewKind : SourceKind
    {
        public override string Name => "a DataView";

        public override bool Handles(Type sourceType) => typeof(DataView).IsAssignableFrom(sourceType);

        public override Func<TSource, TTarget>? One<TSource, TTarget>() => null;

        public override Action<TSource, TTarget>? Fill<TSource, TTarget>() => null;

        public override Func<TSource, List<TTarget>> Many<TSource, TTarget>()
            => Adapt<DataView, TSource, List<TTarget>>(view => RowMappers<TTarget>.MapAll(new ViewReader(view)));

        public override Func<TSource, IEnumerable<TTarget>> Stream<TSource, TTarget>()
            => Adapt<DataView, TSource, IEnumerable<TTarget>>(view => RowMappers<TTarget>.Stream(new ViewReader(view)));

        public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample) => throw NoMethodForMany("A DataView");

        public override Action<TSource, TWriter, int>? WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => null;

        public override Func<TSource, TWriter, long> WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        {
            RowWriters<TWriter, TName> writers = RowWriters<TWriter, TName>.Of(table);
            return AdaptCount<DataView, TSource, TWriter>((view, writer) => writers.WriteAll(new ViewReader(view), writer));
        }

        public override WriteAwaited<TSource, TWriter> WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        {
            RowWriters<TWriter, TName> writers = RowWriters<TWriter, TName>.Of(table);
            return AdaptAwaited<DataView, TSource, TWriter>((view, writer, written, cancellationToken)
                => writers.WriteAllAsync(new ViewReader(view), writer, written, cancellationToken));
        }

        public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => throw NoMethodForMany("A DataView");

        public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => RowWriters<TWriter, TName>.Of(table).PlanOf(new ViewReader((DataView)(object)sample!));
    }

    /// <summary>Readers, and records that are not readers: the row they are on.</summary>
    private sealed class RecordKind : SourceKind
    {
        public override string Name => "a data record";

        public override bool Handles(Type sourceType) => typeof(IDataRecord).IsAssignableFrom(sourceType);

        public override Func<TSource, TTarget> One<TSource, TTarget>()
            => typeof(DbDataReader).IsAssignableFrom(typeof(TSource))
                ? Adapt<DbDataReader, TSource, TTarget>(reader => RowMappers<TTarget>.For(reader)(reader))
                : Adapt<IDataRecord, TSource, TTarget>(record => record is DbDataReader reader
                    ? RowMappers<TTarget>.For(reader)(reader)
                    : RowMappers<TTarget>.ForRecord(record)(record));

        public override Action<TSource, TTarget> Fill<TSource, TTarget>()
            => typeof(DbDataReader).IsAssignableFrom(typeof(TSource))
                ? AdaptFill<DbDataReader, TSource, TTarget>(RowMappers<TTarget>.Fill)
                : AdaptFill<IDataRecord, TSource, TTarget>(RowMappers<TTarget>.Fill);

        public override Func<TSource, List<TTarget>>? Many<TSource, TTarget>()
        {
            if (typeof(DbDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return Adapt<DbDataReader, TSource, List<TTarget>>(RowMappers<TTarget>.MapAll);
            }

            if (typeof(IDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return Adapt<IDataReader, TSource, List<TTarget>>(RowMappers<TTarget>.MapAll);
            }

            // A record that is a sequence of something is mapped as that sequence.
            if (CollectionMaps.ElementType(typeof(TSource)) != null)
            {
                return null;
            }

            // Declared as a record only: it can be moved on if it turns out to be a reader.
            return Adapt<IDataRecord, TSource, List<TTarget>>(record => record is IDataReader reader
                ? RowMappers<TTarget>.MapAll(reader)
                : throw new InvalidOperationException("A data record that is not a reader is one item. Use Map."));
        }

        public override Func<TSource, CancellationToken, Task<List<TTarget>>>? ManyAsync<TSource, TTarget>()
        {
            if (typeof(DbDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return AdaptAsync<DbDataReader, TSource, Task<List<TTarget>>>(RowMappers<TTarget>.MapAllAsync);
            }

            // Declared as an interface: a reader that turns out to be one that can be awaited is.
            return Many<TSource, TTarget>() is { } many
                ? (sources, cancellationToken) => sources is DbDataReader reader
                    ? RowMappers<TTarget>.MapAllAsync(reader, cancellationToken)
                    : Task.FromResult(many(sources))
                : null;
        }

        public override Func<TSource, IEnumerable<TTarget>>? Stream<TSource, TTarget>()
        {
            if (typeof(DbDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return Adapt<DbDataReader, TSource, IEnumerable<TTarget>>(RowMappers<TTarget>.Stream);
            }

            if (typeof(IDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return Adapt<IDataReader, TSource, IEnumerable<TTarget>>(RowMappers<TTarget>.Stream);
            }

            // A record that is a sequence of something is handed out as that sequence.
            if (CollectionMaps.ElementType(typeof(TSource)) != null)
            {
                return null;
            }

            return Adapt<IDataRecord, TSource, IEnumerable<TTarget>>(record => record is IDataReader reader
                ? RowMappers<TTarget>.Stream(reader)
                : throw new InvalidOperationException("A data record that is not a reader is one item. Use Map."));
        }

        public override Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>>? StreamAsync<TSource, TTarget>()
        {
            if (typeof(DbDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return AdaptAsync<DbDataReader, TSource, IAsyncEnumerable<TTarget>>(RowMappers<TTarget>.StreamAsync);
            }

            return Stream<TSource, TTarget>() is { } stream
                ? (sources, cancellationToken) => sources is DbDataReader reader
                    ? RowMappers<TTarget>.StreamAsync(reader, cancellationToken)
                    : Streams.Async(stream(sources), cancellationToken)
                : null;
        }

        public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample)
            => sample is DbDataReader reader
                ? Adapt<DbDataReader, TSource, TTarget>(RowMappers<TTarget>.For(reader))
                : Adapt<IDataRecord, TSource, TTarget>(RowMappers<TTarget>.ForRecord((IDataRecord)sample!));

        public override Action<TSource, TWriter, int> WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        {
            RowWriters<TWriter, TName> writers = RowWriters<TWriter, TName>.Of(table);

            return typeof(DbDataReader).IsAssignableFrom(typeof(TSource))
                ? AdaptWrite<DbDataReader, TSource, TWriter>(writers.Write)
                : AdaptWrite<IDataRecord, TSource, TWriter>(writers.Write);
        }

        public override Func<TSource, TWriter, long>? WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        {
            RowWriters<TWriter, TName> writers = RowWriters<TWriter, TName>.Of(table);

            if (typeof(DbDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return AdaptCount<DbDataReader, TSource, TWriter>(writers.WriteAll);
            }

            if (typeof(IDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return AdaptCount<IDataReader, TSource, TWriter>(writers.WriteAll);
            }

            // A record that is a sequence of something is written as that sequence.
            if (CollectionMaps.ElementType(typeof(TSource)) != null)
            {
                return null;
            }

            // Declared as a record only: it can be moved on if it turns out to be a reader.
            return AdaptCount<IDataRecord, TSource, TWriter>((record, writer) => record is IDataReader reader
                ? writers.WriteAll(reader, writer)
                : throw WriteKinds.OneItem("A data record that is not a reader"));
        }

        public override WriteAwaited<TSource, TWriter>? WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        {
            RowWriters<TWriter, TName> writers = RowWriters<TWriter, TName>.Of(table);

            if (typeof(DbDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return AdaptAwaited<DbDataReader, TSource, TWriter>(writers.WriteAllAsync);
            }

            if (typeof(IDataReader).IsAssignableFrom(typeof(TSource)))
            {
                return AdaptAwaited<IDataReader, TSource, TWriter>(writers.WriteAllAsync);
            }

            // As for WriteMany: a record is moved on where it turns out to be a reader, and one that is a sequence is that sequence.
            return CollectionMaps.ElementType(typeof(TSource)) != null
                ? null
                : AdaptAwaited<IDataRecord, TSource, TWriter>((record, writer, written, cancellationToken) => record is IDataReader reader
                    ? writers.WriteAllAsync(reader, writer, written, cancellationToken)
                    : throw WriteKinds.OneItem("A data record that is not a reader"));
        }

        public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => sample is DbDataReader reader
                ? AdaptStart<DbDataReader, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).ReaderFor(reader))
                : AdaptStart<IDataRecord, TSource, TWriter>(RowWriters<TWriter, TName>.Of(table).RecordFor((IDataRecord)sample!));

        public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
            => RowWriters<TWriter, TName>.Of(table).PlanOf((IDataRecord)sample!);
    }
}
