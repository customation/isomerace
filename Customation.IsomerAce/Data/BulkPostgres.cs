using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;

namespace Customation.IsomerAce.Data;

/// <summary>
/// Writes rows to PostgreSQL with binary <c>COPY</c> through Npgsql's
/// <c>NpgsqlBinaryImporter</c>. The library references no provider: the
/// calls are found on the connection's class and compiled once per
/// connection class, and each column's typed write once per value type and
/// database type.
/// </summary>
/// <remarks>
/// <c>COPY</c> is one statement: it takes part in the connection's
/// transaction if there is one, and is all or nothing on its own if there is
/// not. An importer disposed before it completes cancels the copy.
/// A <see cref="DateTime"/> is written by the kind of the column. Into
/// <c>timestamp without time zone</c> it is the clock time the value holds,
/// whatever its kind. Into <c>timestamp with time zone</c> a UTC value is
/// written as it is, a local one is converted to UTC, and an unspecified one
/// is taken as UTC. A <see cref="DateTimeOffset"/> reaches either as a UTC
/// <see cref="DateTime"/>. These rules are for single values: the elements
/// of an array column go to Npgsql as they are. A command timeout of zero
/// means no limit.
/// </remarks>
internal static class BulkPostgres
{
    private static readonly ConcurrentDictionary<Type, Calls> Known = new();

    public static long Write(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source, int? commandTimeout)
    {
        Calls calls = Known.GetOrAdd(connection.GetType(), Calls.Find);
        ColumnWriter[] writers = Writers(calls, columns);
        object importer = calls.Begin(connection, CopyCommand(table, columns));

        using ((IDisposable)importer)
        {
            if (commandTimeout is int seconds)
            {
                calls.Timeout(importer, Limit(seconds));
            }

            while (source.Read())
            {
                calls.StartRow(importer);

                foreach (ColumnWriter writer in writers)
                {
                    writer.Write(importer, source);
                }
            }

            return (long)calls.Complete(importer);
        }
    }

    public static async Task<long> WriteAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        int? commandTimeout, CancellationToken cancellationToken)
    {
        Calls calls = Known.GetOrAdd(connection.GetType(), Calls.Find);
        ColumnWriter[] writers = Writers(calls, columns);
        object importer = await calls.BeginAsync(connection, CopyCommand(table, columns), cancellationToken).ConfigureAwait(false);

        await using ((IAsyncDisposable)importer)
        {
            if (commandTimeout is int seconds)
            {
                calls.Timeout(importer, Limit(seconds));
            }

            while (await source.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                await calls.StartRowAsync(importer, cancellationToken).ConfigureAwait(false);

                foreach (ColumnWriter writer in writers)
                {
                    await writer.WriteAsync(importer, source, cancellationToken).ConfigureAwait(false);
                }
            }

            return (long)await calls.CompleteAsync(importer, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The importer's timeout for a command timeout in seconds. As for a
    /// command, zero means no limit, and that is what a zero is to the
    /// importer too. A negative time is not: some versions of Npgsql take it
    /// for a limit that has run out.
    /// </summary>
    private static TimeSpan Limit(int seconds) => seconds > 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;

    /// <summary><c>COPY table ("a", "b") FROM STDIN (FORMAT BINARY)</c>.</summary>
    private static string CopyCommand(string table, BulkColumn[] columns)
    {
        StringBuilder command = new("COPY ");
        command.Append(table).Append(" (");

        for (int j = 0; j < columns.Length; j++)
        {
            command.Append(j > 0 ? ", " : "").Append(BulkPlan.Quote(columns[j].Name, '"'));
        }

        return command.Append(") FROM STDIN (FORMAT BINARY)").ToString();
    }

    private static ColumnWriter[] Writers(Calls calls, BulkColumn[] columns)
    {
        WriterFactory factory = new(calls);
        ColumnWriter[] writers = new ColumnWriter[columns.Length];

        for (int j = 0; j < columns.Length; j++)
        {
            writers[j] = columns[j].Create(factory);
        }

        return writers;
    }

    /// <summary>
    /// The type name to write a column's values as: the name the schema
    /// reports, without its size or precision (<c>numeric(10,2)</c> is
    /// <c>numeric</c>, <c>timestamp(3) with time zone</c> is
    /// <c>timestamp with time zone</c>). Null when there is none.
    /// </summary>
    private static string? TypeName(string reported)
    {
        StringBuilder name = new(reported.Length);
        int depth = 0;

        foreach (char c in reported)
        {
            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (depth == 0 && !(c == ' ' && (name.Length == 0 || name[^1] == ' ')))
            {
                name.Append(c);
            }
        }

        string trimmed = name.ToString().TrimEnd();
        return trimmed.Length == 0 ? null : trimmed.Replace(" [", "[", StringComparison.Ordinal);
    }

    /// <summary>Writes one column's value of the current row; one virtual call per value.</summary>
    private abstract class ColumnWriter
    {
        public abstract void Write(object importer, DbDataReader source);

        public abstract Task WriteAsync(object importer, DbDataReader source, CancellationToken cancellationToken);
    }

    private sealed class ColumnWriter<T>(BulkColumn<T> column, Calls calls, Action<object, T> write,
        Func<object, T, CancellationToken, Task> writeAsync) : ColumnWriter
    {
        public override void Write(object importer, DbDataReader source)
        {
            if (column.TryGet(source, out T value))
            {
                write(importer, value);
            }
            else
            {
                calls.WriteNull(importer);
            }
        }

        public override Task WriteAsync(object importer, DbDataReader source, CancellationToken cancellationToken)
            => column.TryGet(source, out T value)
                ? writeAsync(importer, value, cancellationToken)
                : calls.WriteNullAsync(importer, cancellationToken);
    }

    /// <summary>
    /// A <see cref="DateTime"/> for <c>timestamp without time zone</c>: Npgsql
    /// takes only the unspecified kind there, so every value is written as the
    /// clock time it holds, whatever its kind.
    /// </summary>
    private sealed class ClockWriter(BulkColumn<DateTime> column, Calls calls, Action<object, DateTime> write,
        Func<object, DateTime, CancellationToken, Task> writeAsync) : ColumnWriter
    {
        public override void Write(object importer, DbDataReader source)
        {
            if (column.TryGet(source, out DateTime value))
            {
                write(importer, DateTime.SpecifyKind(value, DateTimeKind.Unspecified));
            }
            else
            {
                calls.WriteNull(importer);
            }
        }

        public override Task WriteAsync(object importer, DbDataReader source, CancellationToken cancellationToken)
            => column.TryGet(source, out DateTime value)
                ? writeAsync(importer, DateTime.SpecifyKind(value, DateTimeKind.Unspecified), cancellationToken)
                : calls.WriteNullAsync(importer, cancellationToken);
    }

    /// <summary>
    /// A <see cref="DateTime"/> for <c>timestamp with time zone</c>: Npgsql
    /// takes only UTC there. A UTC value is written as it is, a local one is
    /// converted, and an unspecified one is taken as UTC, as the CSV reader
    /// and the engine read text that has no zone.
    /// </summary>
    private sealed class UtcWriter(BulkColumn<DateTime> column, Calls calls, Action<object, DateTime> write,
        Func<object, DateTime, CancellationToken, Task> writeAsync) : ColumnWriter
    {
        public override void Write(object importer, DbDataReader source)
        {
            if (column.TryGet(source, out DateTime value))
            {
                write(importer, Utc(value));
            }
            else
            {
                calls.WriteNull(importer);
            }
        }

        public override Task WriteAsync(object importer, DbDataReader source, CancellationToken cancellationToken)
            => column.TryGet(source, out DateTime value)
                ? writeAsync(importer, Utc(value), cancellationToken)
                : calls.WriteNullAsync(importer, cancellationToken);

        private static DateTime Utc(DateTime value) => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }

    private sealed class WriterFactory(Calls calls) : IBulkColumnFactory<ColumnWriter>
    {
        public ColumnWriter Create<T>(BulkColumn<T> column)
        {
            string? typeName = TypeName(column.DataTypeName);
            Action<object, T> write = calls.Write<T>(typeName);
            Func<object, T, CancellationToken, Task> writeAsync = calls.WriteAsync<T>(typeName);

            if (typeof(T) == typeof(DateTime))
            {
                BulkColumn<DateTime> dates = (BulkColumn<DateTime>)(object)column;
                Action<object, DateTime> writeDate = (Action<object, DateTime>)(object)write;
                Func<object, DateTime, CancellationToken, Task> writeDateAsync = (Func<object, DateTime, CancellationToken, Task>)(object)writeAsync;

                switch (typeName)
                {
                    case "timestamp" or "timestamp without time zone":
                        return new ClockWriter(dates, calls, writeDate, writeDateAsync);
                    case "timestamptz" or "timestamp with time zone":
                        return new UtcWriter(dates, calls, writeDate, writeDateAsync);
                }
            }

            return new ColumnWriter<T>(column, calls, write, writeAsync);
        }
    }

    /// <summary>The members of one version of Npgsql's connection and importer, compiled into delegates.</summary>
    private sealed class Calls
    {
        private static readonly MethodInfo AsObjectMethod = typeof(Calls).GetMethod(nameof(AsObject), BindingFlags.NonPublic | BindingFlags.Static)!;

        private readonly ConcurrentDictionary<(Type Value, string? TypeName), Delegate> _writes = new();
        private readonly ConcurrentDictionary<(Type Value, string? TypeName), Delegate> _writesAsync = new();
        private Type _importerType = null!;

        public Func<DbConnection, string, object> Begin { get; private set; } = null!;

        public Func<DbConnection, string, CancellationToken, Task<object>> BeginAsync { get; private set; } = null!;

        public Action<object> StartRow { get; private set; } = null!;

        public Func<object, CancellationToken, Task> StartRowAsync { get; private set; } = null!;

        public Action<object> WriteNull { get; private set; } = null!;

        public Func<object, CancellationToken, Task> WriteNullAsync { get; private set; } = null!;

        public Func<object, ulong> Complete { get; private set; } = null!;

        public Func<object, CancellationToken, ValueTask<ulong>> CompleteAsync { get; private set; } = null!;

        public Action<object, TimeSpan> Timeout { get; private set; } = null!;

        /// <summary>
        /// <c>importer.Write&lt;T&gt;(value, typeName)</c>, or
        /// <c>importer.Write&lt;T&gt;(value)</c> when there is no type name.
        /// </summary>
        public Action<object, T> Write<T>(string? typeName)
            => (Action<object, T>)_writes.GetOrAdd((typeof(T), typeName), key =>
            {
                ParameterExpression importer = Expression.Parameter(typeof(object), "importer");
                ParameterExpression value = Expression.Parameter(typeof(T), "value");
                Type[] rest = key.TypeName == null ? [] : [typeof(string)];
                Expression[] arguments = key.TypeName == null ? [value] : [value, Expression.Constant(key.TypeName)];

                return Expression.Lambda<Action<object, T>>(
                    Expression.Call(Expression.Convert(importer, _importerType),
                        Generic("Write", rest).MakeGenericMethod(typeof(T)), arguments),
                    importer, value).Compile();
            });

        /// <summary>As <see cref="Write{T}"/>, through <c>WriteAsync</c>.</summary>
        public Func<object, T, CancellationToken, Task> WriteAsync<T>(string? typeName)
            => (Func<object, T, CancellationToken, Task>)_writesAsync.GetOrAdd((typeof(T), typeName), key =>
            {
                ParameterExpression importer = Expression.Parameter(typeof(object), "importer");
                ParameterExpression value = Expression.Parameter(typeof(T), "value");
                ParameterExpression cancellationToken = Expression.Parameter(typeof(CancellationToken), "cancellationToken");
                Type[] rest = key.TypeName == null ? [typeof(CancellationToken)] : [typeof(string), typeof(CancellationToken)];
                Expression[] arguments = key.TypeName == null
                    ? [value, cancellationToken]
                    : [value, Expression.Constant(key.TypeName), cancellationToken];

                return Expression.Lambda<Func<object, T, CancellationToken, Task>>(
                    Expression.Call(Expression.Convert(importer, _importerType),
                        Generic("WriteAsync", rest).MakeGenericMethod(typeof(T)), arguments),
                    importer, value, cancellationToken).Compile();
            });

        public static Calls Find(Type connectionType)
        {
            MethodInfo begin = Method(connectionType, "BeginBinaryImport", [typeof(string)]);
            MethodInfo beginAsync = Method(connectionType, "BeginBinaryImportAsync", [typeof(string), typeof(CancellationToken)]);
            Type importerType = begin.ReturnType;

            ParameterExpression connection = Expression.Parameter(typeof(DbConnection), "connection");
            ParameterExpression command = Expression.Parameter(typeof(string), "command");
            ParameterExpression importer = Expression.Parameter(typeof(object), "importer");
            ParameterExpression cancellationToken = Expression.Parameter(typeof(CancellationToken), "cancellationToken");
            ParameterExpression timeout = Expression.Parameter(typeof(TimeSpan), "timeout");
            Expression typedConnection = Expression.Convert(connection, connectionType);
            Expression typed = Expression.Convert(importer, importerType);

            PropertyInfo timeoutProperty = importerType.GetProperty("Timeout", BindingFlags.Public | BindingFlags.Instance)
                ?? throw Missing(importerType, "property Timeout");

            return new Calls
            {
                _importerType = importerType,
                Begin = Expression.Lambda<Func<DbConnection, string, object>>(
                    Expression.Convert(Expression.Call(typedConnection, begin, command), typeof(object)),
                    connection, command).Compile(),
                BeginAsync = Expression.Lambda<Func<DbConnection, string, CancellationToken, Task<object>>>(
                    Expression.Call(AsObjectMethod.MakeGenericMethod(importerType),
                        Expression.Call(typedConnection, beginAsync, command, cancellationToken)),
                    connection, command, cancellationToken).Compile(),
                StartRow = Expression.Lambda<Action<object>>(
                    Expression.Call(typed, Method(importerType, "StartRow", [])), importer).Compile(),
                StartRowAsync = Expression.Lambda<Func<object, CancellationToken, Task>>(
                    Expression.Call(typed, Method(importerType, "StartRowAsync", [typeof(CancellationToken)]), cancellationToken),
                    importer, cancellationToken).Compile(),
                WriteNull = Expression.Lambda<Action<object>>(
                    Expression.Call(typed, Method(importerType, "WriteNull", [])), importer).Compile(),
                WriteNullAsync = Expression.Lambda<Func<object, CancellationToken, Task>>(
                    Expression.Call(typed, Method(importerType, "WriteNullAsync", [typeof(CancellationToken)]), cancellationToken),
                    importer, cancellationToken).Compile(),
                Complete = Expression.Lambda<Func<object, ulong>>(
                    Expression.Call(typed, Method(importerType, "Complete", [])), importer).Compile(),
                CompleteAsync = Expression.Lambda<Func<object, CancellationToken, ValueTask<ulong>>>(
                    Expression.Call(typed, Method(importerType, "CompleteAsync", [typeof(CancellationToken)]), cancellationToken),
                    importer, cancellationToken).Compile(),
                Timeout = Expression.Lambda<Action<object, TimeSpan>>(
                    Expression.Assign(Expression.Property(typed, timeoutProperty), timeout), importer, timeout).Compile(),
            };
        }

        /// <summary>
        /// The generic method of the importer named <paramref name="name"/>
        /// that takes a value of its type parameter followed by <paramref name="rest"/>.
        /// </summary>
        private MethodInfo Generic(string name, Type[] rest)
        {
            foreach (MethodInfo method in _importerType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.Name != name || !method.IsGenericMethodDefinition || method.GetGenericArguments().Length != 1)
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                bool matches = parameters.Length == rest.Length + 1 && parameters[0].ParameterType.IsGenericParameter;

                for (int i = 0; i < rest.Length && matches; i++)
                {
                    matches = parameters[i + 1].ParameterType == rest[i];
                }

                if (matches)
                {
                    return method;
                }
            }

            throw Missing(_importerType, $"method {name}<T>(T{string.Concat(rest.Select(type => ", " + type.Name))})");
        }

        private static async Task<object> AsObject<TImporter>(Task<TImporter> importer) where TImporter : class
            => await importer.ConfigureAwait(false);

        private static MethodInfo Method(Type type, string name, Type[] parameters)
            => type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, parameters)
                ?? throw Missing(type, $"method {name}({string.Join(", ", parameters.Select(parameter => parameter.Name))})");

        private static NotSupportedException Missing(Type type, string member)
            => new($"Bulk inserts into PostgreSQL need the {member} of {type.FullName}, which this version does not have. "
                + "Use a newer version of Npgsql.");
    }
}
