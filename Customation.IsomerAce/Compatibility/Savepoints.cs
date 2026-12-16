#if NETSTANDARD2_0
using System.Collections.Concurrent;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;

namespace Customation.IsomerAce;

/// <summary>
/// Savepoints on <see cref="DbTransaction"/>, which this runtime's base class
/// has no members for. A provider that has them has them as its own public
/// methods <c>Save(string)</c>, <c>Rollback(string)</c> and <c>Release(string)</c>:
/// they are found by reflection, once for each transaction class, and called
/// through compiled delegates. A provider without <c>Save</c> and
/// <c>Rollback</c> has no savepoints, and one without <c>Release</c> throws
/// <see cref="NotSupportedException"/> there, as the base class of newer
/// runtimes does.
/// </summary>
internal static class Savepoints
{
    private static readonly ConcurrentDictionary<Type, Calls> Known = new();

    extension(DbTransaction transaction)
    {
        /// <summary>Whether the provider's transaction can set a savepoint and go back to it.</summary>
        public bool SupportsSavepoints => Known.GetOrAdd(transaction.GetType(), Calls.Find).Save != null;

        public void Save(string savepointName) => Calls.Require(transaction, Known.GetOrAdd(transaction.GetType(), Calls.Find).Save)(transaction, savepointName);

        public void Rollback(string savepointName) => Calls.Require(transaction, Known.GetOrAdd(transaction.GetType(), Calls.Find).Rollback)(transaction, savepointName);

        public void Release(string savepointName) => Calls.Require(transaction, Known.GetOrAdd(transaction.GetType(), Calls.Find).Release)(transaction, savepointName);

        public Task SaveAsync(string savepointName, CancellationToken cancellationToken = default)
            => Run(() => transaction.Save(savepointName), cancellationToken);

        public Task RollbackAsync(string savepointName, CancellationToken cancellationToken = default)
            => Run(() => transaction.Rollback(savepointName), cancellationToken);

        public Task ReleaseAsync(string savepointName, CancellationToken cancellationToken = default)
            => Run(() => transaction.Release(savepointName), cancellationToken);
    }

    private static Task Run(Action action, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        try
        {
            action();
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            return Task.FromException(exception);
        }
    }

    /// <summary>The savepoint methods of one transaction class; null for one it does not have.</summary>
    private sealed class Calls
    {
        public Action<DbTransaction, string>? Save { get; private init; }

        public Action<DbTransaction, string>? Rollback { get; private init; }

        public Action<DbTransaction, string>? Release { get; private init; }

        public static Calls Find(Type type)
        {
            Action<DbTransaction, string>? save = Compile(type, "Save");
            Action<DbTransaction, string>? rollback = Compile(type, "Rollback");

            // Without both of these the transaction has no savepoints, whatever else it has.
            return save == null || rollback == null
                ? new Calls()
                : new Calls { Save = save, Rollback = rollback, Release = Compile(type, "Release") };
        }

        public static Action<DbTransaction, string> Require(DbTransaction transaction, Action<DbTransaction, string>? call)
            => call ?? throw new NotSupportedException(
                $"{transaction.GetType().FullName} does not support this savepoint operation.");

        private static Action<DbTransaction, string>? Compile(Type type, string name)
        {
            MethodInfo? method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance, null, [typeof(string)], null);
            if (method == null)
            {
                return null;
            }

            ParameterExpression transaction = Expression.Parameter(typeof(DbTransaction));
            ParameterExpression savepoint = Expression.Parameter(typeof(string));
            return Expression.Lambda<Action<DbTransaction, string>>(
                Expression.Call(Expression.Convert(transaction, type), method, savepoint), transaction, savepoint).Compile();
        }
    }
}
#endif
