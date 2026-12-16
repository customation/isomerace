using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Customation.IsomerAce.IntegrationTests;

/// <summary>
/// A connection class that only holds a real one and passes every call on to
/// it: the shape of a profiling or retrying connection. Its class name is
/// not a provider's, so a bulk insert through it takes the general writer.
/// </summary>
internal sealed class WrappedConnection(DbConnection inner) : DbConnection
{
    [AllowNull]
    public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }

    public override string Database => inner.Database;

    public override string DataSource => inner.DataSource;

    public override string ServerVersion => inner.ServerVersion;

    public override ConnectionState State => inner.State;

    public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);

    public override void Close() => inner.Close();

    public override void Open() => inner.Open();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => inner.BeginTransaction(isolationLevel);

    protected override DbCommand CreateDbCommand() => inner.CreateCommand();
}

/// <summary>A transaction of a class that is no provider's: it passes every call on to a real one.</summary>
internal sealed class WrappedTransaction(DbTransaction inner) : DbTransaction
{
    public override IsolationLevel IsolationLevel => inner.IsolationLevel;

    protected override DbConnection? DbConnection => inner.Connection;

    public override void Commit() => inner.Commit();

    public override void Rollback() => inner.Rollback();
}
