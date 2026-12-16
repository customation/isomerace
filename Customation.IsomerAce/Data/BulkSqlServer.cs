using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Customation.IsomerAce.Data;

/// <summary>
/// Writes rows to SQL Server with the provider's <c>SqlBulkCopy</c>, which
/// pulls them from a <see cref="BulkReader"/>. The library references no
/// provider: the calls are found in the connection's own assembly, for
/// Microsoft.Data.SqlClient and System.Data.SqlClient alike, and compiled
/// once per connection class.
/// </summary>
/// <remarks>
/// Constraints are checked and triggers fire, as for an insert. Without a
/// transaction of the caller's, the copy runs in one transaction of its own
/// and one batch, so either all rows are written or none. A transaction of the
/// caller's must be the provider's own <c>SqlTransaction</c>. A command
/// timeout of zero, or none, means no limit on the copy.
/// </remarks>
internal static class BulkSqlServer
{
    private static readonly ConcurrentDictionary<Type, Calls> Known = new();

    /// <summary>
    /// Whether <paramref name="transaction"/> is SQL Server's own, by the
    /// class's name or one it derives from. Its <c>SupportsSavepoints</c> is
    /// false, though it has them: <c>save transaction</c> and
    /// <c>rollback transaction</c> with a name work inside it.
    /// </summary>
    public static bool Owns(DbTransaction transaction)
    {
        for (Type? type = transaction.GetType(); type != null; type = type.BaseType)
        {
            if (type.FullName is "Microsoft.Data.SqlClient.SqlTransaction" or "System.Data.SqlClient.SqlTransaction")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Runs one statement in the transaction, on the connection it belongs to.</summary>
    public static void Run(DbTransaction transaction, string sql)
    {
        using DbCommand command = Command(transaction, sql);
        command.ExecuteNonQuery();
    }

    /// <summary>As <see cref="Run"/>, without blocking.</summary>
    public static async Task RunAsync(DbTransaction transaction, string sql, CancellationToken cancellationToken)
    {
#if !NETSTANDARD2_0
        await
#endif
        using DbCommand command = Command(transaction, sql);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DbCommand Command(DbTransaction transaction, string sql)
    {
        DbCommand command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    /// <summary>Throws when <paramref name="transaction"/> is not of the provider's transaction class.</summary>
    /// <exception cref="ArgumentException">The transaction is of another class.</exception>
    public static void Check(DbConnection connection, DbTransaction transaction)
        => Known.GetOrAdd(connection.GetType(), Calls.Find).Check(transaction);

    public static long Write(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity)
    {
        Calls calls = Known.GetOrAdd(connection.GetType(), Calls.Find);
        BulkReader reader = new(source, columns);

        using IDisposable copy = calls.Open(connection, table, columns, transaction, commandTimeout, keepIdentity);
        calls.WriteToServer(copy, reader);
        return calls.RowsCopied?.Invoke(copy) ?? reader.Rows;
    }

    public static async Task<long> WriteAsync(DbConnection connection, string table, BulkColumn[] columns, DbDataReader source,
        DbTransaction? transaction, int? commandTimeout, bool keepIdentity, CancellationToken cancellationToken)
    {
        Calls calls = Known.GetOrAdd(connection.GetType(), Calls.Find);
        BulkReader reader = new(source, columns);

        using IDisposable copy = calls.Open(connection, table, columns, transaction, commandTimeout, keepIdentity);
        await calls.WriteToServerAsync(copy, reader, cancellationToken).ConfigureAwait(false);
        return calls.RowsCopied?.Invoke(copy) ?? reader.Rows;
    }

    /// <summary>The members of one provider's <c>SqlBulkCopy</c>, compiled into delegates.</summary>
    private sealed class Calls
    {
        private Func<DbConnection, int, DbTransaction?, IDisposable> _create = null!;
        private Action<object, string> _destinationTableName = null!;
        private Action<object, int> _batchSize = null!;
        private Action<object, int> _bulkCopyTimeout = null!;
        private Action<object, bool> _enableStreaming = null!;
        private Action<object, int, string> _addMapping = null!;
        private Type _transactionType = null!;
        private int _always;
        private int _keepIdentity;
        private int _internalTransaction;

        public Action<object, DbDataReader> WriteToServer { get; private set; } = null!;

        public Func<object, DbDataReader, CancellationToken, Task> WriteToServerAsync { get; private set; } = null!;

        /// <summary>The rows the copy wrote; null for a version that does not count them.</summary>
        public Func<object, long>? RowsCopied { get; private set; }

        /// <summary>Throws when <paramref name="transaction"/> is not of the provider's transaction class.</summary>
        public void Check(DbTransaction transaction)
        {
            if (!_transactionType.IsInstanceOfType(transaction))
            {
                throw new ArgumentException(
                    $"The transaction is a {transaction.GetType().FullName}, not a {_transactionType.FullName}: "
                    + "a bulk copy needs the provider's own transaction.",
                    nameof(transaction));
            }
        }

        /// <summary>A copy into <paramref name="table"/> with every column mapped by ordinal to its destination name.</summary>
        public IDisposable Open(DbConnection connection, string table, BulkColumn[] columns, DbTransaction? transaction,
            int? commandTimeout, bool keepIdentity)
        {
            // An internal transaction cannot be combined with the caller's.
            int options = _always | (keepIdentity ? _keepIdentity : 0) | (transaction == null ? _internalTransaction : 0);
            IDisposable copy = _create(connection, options, transaction);

            try
            {
                _destinationTableName(copy, table);
                _batchSize(copy, 0);
                _enableStreaming(copy, true);

                // The provider's default is 30 seconds for the whole copy, which
                // a large load passes. Without a command timeout there is no limit.
                _bulkCopyTimeout(copy, commandTimeout ?? 0);

                for (int j = 0; j < columns.Length; j++)
                {
                    _addMapping(copy, j, columns[j].Name);
                }

                return copy;
            }
            catch
            {
                copy.Dispose();
                throw;
            }
        }

        public static Calls Find(Type connectionType)
        {
            string space = connectionType.Namespace!;
            Assembly assembly = connectionType.Assembly;
            Type copyType = Required(assembly, space + ".SqlBulkCopy");
            Type optionsType = Required(assembly, space + ".SqlBulkCopyOptions");
            Type transactionType = Required(assembly, space + ".SqlTransaction");

            ConstructorInfo constructor = copyType.GetConstructor([connectionType, optionsType, transactionType])
                ?? throw Missing(copyType, "constructor (SqlConnection, SqlBulkCopyOptions, SqlTransaction)");

            ParameterExpression connection = Expression.Parameter(typeof(DbConnection), "connection");
            ParameterExpression options = Expression.Parameter(typeof(int), "options");
            ParameterExpression transaction = Expression.Parameter(typeof(DbTransaction), "transaction");
            ParameterExpression copy = Expression.Parameter(typeof(object), "copy");
            Expression typed = Expression.Convert(copy, copyType);

            PropertyInfo mappings = Property(copyType, "ColumnMappings");
            MethodInfo add = mappings.PropertyType.GetMethod("Add", [typeof(int), typeof(string)])
                ?? throw Missing(mappings.PropertyType, "method Add(int, string)");
            ParameterExpression index = Expression.Parameter(typeof(int), "index");
            ParameterExpression name = Expression.Parameter(typeof(string), "name");

            ParameterExpression reader = Expression.Parameter(typeof(DbDataReader), "reader");
            ParameterExpression cancellationToken = Expression.Parameter(typeof(CancellationToken), "cancellationToken");
            MethodInfo write = MostSpecific(copyType, "WriteToServer", [])
                ?? throw Missing(copyType, "method WriteToServer(DbDataReader)");
            MethodInfo writeAsync = MostSpecific(copyType, "WriteToServerAsync", [typeof(CancellationToken)])
                ?? throw Missing(copyType, "method WriteToServerAsync(DbDataReader, CancellationToken)");

            PropertyInfo? rowsCopied = copyType.GetProperty("RowsCopied64") ?? copyType.GetProperty("RowsCopied");

            return new Calls
            {
                _transactionType = transactionType,
                _create = Expression.Lambda<Func<DbConnection, int, DbTransaction?, IDisposable>>(
                    Expression.Convert(
                        Expression.New(constructor,
                            Expression.Convert(connection, connectionType),
                            Expression.Convert(options, optionsType),
                            Expression.Convert(transaction, transactionType)),
                        typeof(IDisposable)),
                    connection, options, transaction).Compile(),
                _destinationTableName = Setter<string>(copyType, "DestinationTableName"),
                _batchSize = Setter<int>(copyType, "BatchSize"),
                _bulkCopyTimeout = Setter<int>(copyType, "BulkCopyTimeout"),
                _enableStreaming = Setter<bool>(copyType, "EnableStreaming"),
                _addMapping = Expression.Lambda<Action<object, int, string>>(
                    Expression.Block(typeof(void), Expression.Call(Expression.Property(typed, mappings), add, index, name)),
                    copy, index, name).Compile(),
                _always = Option(optionsType, "CheckConstraints") | Option(optionsType, "FireTriggers"),
                _keepIdentity = Option(optionsType, "KeepIdentity"),
                _internalTransaction = Option(optionsType, "UseInternalTransaction"),
                WriteToServer = Expression.Lambda<Action<object, DbDataReader>>(
                    Expression.Call(typed, write, Expression.Convert(reader, write.GetParameters()[0].ParameterType)),
                    copy, reader).Compile(),
                WriteToServerAsync = Expression.Lambda<Func<object, DbDataReader, CancellationToken, Task>>(
                    Expression.Call(typed, writeAsync,
                        Expression.Convert(reader, writeAsync.GetParameters()[0].ParameterType), cancellationToken),
                    copy, reader, cancellationToken).Compile(),
                RowsCopied = rowsCopied == null
                    ? null
                    : Expression.Lambda<Func<object, long>>(
                        Expression.Convert(Expression.Property(typed, rowsCopied), typeof(long)), copy).Compile(),
            };
        }

        /// <summary>
        /// The method <paramref name="name"/> whose first parameter takes a
        /// <see cref="DbDataReader"/> and whose others are <paramref name="rest"/>.
        /// Of several, the one for the most derived reader type: older
        /// versions only take an <see cref="IDataReader"/>.
        /// </summary>
        private static MethodInfo? MostSpecific(Type copyType, string name, Type[] rest)
        {
            MethodInfo? best = null;

            foreach (MethodInfo method in copyType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                ParameterInfo[] parameters = method.GetParameters();

                if (method.Name != name
                    || parameters.Length != rest.Length + 1
                    || !parameters[0].ParameterType.IsAssignableFrom(typeof(DbDataReader)))
                {
                    continue;
                }

                bool matches = true;
                for (int i = 0; i < rest.Length && matches; i++)
                {
                    matches = parameters[i + 1].ParameterType == rest[i];
                }

                if (matches && (best == null || best.GetParameters()[0].ParameterType.IsAssignableFrom(parameters[0].ParameterType)))
                {
                    best = method;
                }
            }

            return best;
        }

        private static Action<object, TValue> Setter<TValue>(Type copyType, string name)
        {
            PropertyInfo property = Property(copyType, name);
            ParameterExpression copy = Expression.Parameter(typeof(object), "copy");
            ParameterExpression value = Expression.Parameter(typeof(TValue), "value");

            return Expression.Lambda<Action<object, TValue>>(
                Expression.Assign(Expression.Property(Expression.Convert(copy, copyType), property),
                    Expression.Convert(value, property.PropertyType)),
                copy, value).Compile();
        }

        private static PropertyInfo Property(Type copyType, string name)
            => copyType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) ?? throw Missing(copyType, "property " + name);

        private static int Option(Type optionsType, string name)
            => Convert.ToInt32(Enum.Parse(optionsType, name), CultureInfo.InvariantCulture);

        private static Type Required(Assembly assembly, string name)
            => assembly.GetType(name) ?? throw new NotSupportedException(
                $"Bulk inserts into SQL Server need {name}, which {assembly.GetName().Name} does not have. Use a newer version of the provider.");

        private static NotSupportedException Missing(Type type, string member)
            => new($"Bulk inserts into SQL Server need the {member} of {type.FullName}, which this version does not have. "
                + "Use a newer version of the provider.");
    }
}
