#if NETSTANDARD2_0
using System.Data.Common;

namespace Customation.IsomerAce;

/// <summary>
/// The asynchronous members of the database classes that this runtime does not
/// have. Each does its step synchronously and gives back a finished task, as
/// the base classes of newer runtimes do where a provider has nothing better;
/// a failure comes out of the task, not from the call. A provider that
/// implements <see cref="IAsyncDisposable"/> itself is disposed through it.
/// Where the code elsewhere says <c>await using</c> on these classes, this
/// build says <c>using</c>: the compiler wants the interface on the class
/// itself, which a member added from outside cannot give.
/// </summary>
internal static class DbAsync
{
    extension(DbConnection connection)
    {
        public Task CloseAsync() => Run(connection.Close, CancellationToken.None);

        public ValueTask<DbTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<DbTransaction>(Task.FromCanceled<DbTransaction>(cancellationToken));
            }

            try
            {
                return new ValueTask<DbTransaction>(connection.BeginTransaction());
            }
            catch (Exception exception)
            {
                return new ValueTask<DbTransaction>(Task.FromException<DbTransaction>(exception));
            }
        }
    }

    extension(DbCommand command)
    {
        public Task PrepareAsync(CancellationToken cancellationToken = default) => Run(command.Prepare, cancellationToken);

        public ValueTask DisposeAsync() => Dispose(command);
    }

    extension(DbDataReader reader)
    {
        public ValueTask DisposeAsync() => Dispose(reader);
    }

    extension(DbTransaction transaction)
    {
        public Task CommitAsync(CancellationToken cancellationToken = default) => Run(transaction.Commit, cancellationToken);

        public Task RollbackAsync(CancellationToken cancellationToken = default) => Run(transaction.Rollback, cancellationToken);

        public ValueTask DisposeAsync() => Dispose(transaction);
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

    private static ValueTask Dispose(IDisposable resource)
    {
        if (resource is IAsyncDisposable asynchronous)
        {
            return asynchronous.DisposeAsync();
        }

        resource.Dispose();
        return default;
    }
}
#endif
