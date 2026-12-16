using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Customation.IsomerAce.UnitTests;

/// <summary>The savepoint calls a <see cref="SavepointTransaction"/> has been asked for, in order.</summary>
internal sealed class SavepointLog
{
    public List<(string Call, string Name)> Calls { get; } = [];
}

/// <summary>
/// A provider of its own over a real connection: its class is not one the
/// library knows, so bulk inserts take the general path, and it hands out
/// transactions with savepoints or without, as it is told.
/// </summary>
internal sealed class SavepointConnection(DbConnection inner, SavepointLog log, bool savepoints) : DbConnection
{
    public DbConnection Inner => inner;

    [AllowNull]
    public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }

    public override string Database => inner.Database;

    public override string DataSource => inner.DataSource;

    public override string ServerVersion => inner.ServerVersion;

    public override ConnectionState State => inner.State;

    public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);

    public override void Close() => inner.Close();

    public override void Open() => inner.Open();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        DbTransaction real = inner.BeginTransaction(isolationLevel);
        return savepoints ? new SavepointTransaction(this, real, log) : new PlainTransaction(this, real);
    }

    protected override DbCommand CreateDbCommand() => new SavepointCommand(this, inner.CreateCommand());

    // The real connection belongs to whoever made it.
    protected override void Dispose(bool disposing)
    {
    }
}

internal sealed class SavepointCommand(SavepointConnection connection, DbCommand inner) : DbCommand
{
    private DbTransaction? _transaction;

    [AllowNull]
    public override string CommandText { get => inner.CommandText; set => inner.CommandText = value; }

    public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }

    public override CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }

    public override bool DesignTimeVisible { get => inner.DesignTimeVisible; set => inner.DesignTimeVisible = value; }

    public override UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }

    protected override DbConnection? DbConnection { get => connection; set { } }

    protected override DbParameterCollection DbParameterCollection => inner.Parameters;

    protected override DbTransaction? DbTransaction
    {
        get => _transaction;
        set
        {
            _transaction = value;
            inner.Transaction = (value as IWrapsTransaction)?.Inner;
        }
    }

    public override void Cancel() => inner.Cancel();

    public override int ExecuteNonQuery() => inner.ExecuteNonQuery();

    public override object? ExecuteScalar() => inner.ExecuteScalar();

    public override void Prepare() => inner.Prepare();

    protected override DbParameter CreateDbParameter() => inner.CreateParameter();

    // The real reader: it describes the table's columns and carries the rows.
    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => inner.ExecuteReader(behavior);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}

internal interface IWrapsTransaction
{
    DbTransaction Inner { get; }
}

/// <summary>A transaction of a provider that has no savepoints: no member that takes a name, and it does not say it has.</summary>
internal sealed class PlainTransaction(SavepointConnection connection, DbTransaction inner) : DbTransaction, IWrapsTransaction
{
    public DbTransaction Inner => inner;

    public override IsolationLevel IsolationLevel => inner.IsolationLevel;

    protected override DbConnection? DbConnection => connection;

    public override void Commit() => inner.Commit();

    public override void Rollback() => inner.Rollback();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// A transaction with public Save, Rollback and Release that take a name, as
/// SQL Server's and PostgreSQL's have. On .NET Framework they are found by
/// reflection; on newer runtimes they are what the base class's members call.
/// </summary>
internal sealed class SavepointTransaction(SavepointConnection connection, DbTransaction inner, SavepointLog log) : DbTransaction, IWrapsTransaction
{
    public DbTransaction Inner => inner;

    public override IsolationLevel IsolationLevel => inner.IsolationLevel;

    protected override DbConnection? DbConnection => connection;

#if !NETFRAMEWORK
    public override bool SupportsSavepoints => true;
#endif

    public override void Commit() => inner.Commit();

    public override void Rollback() => inner.Rollback();

    public
#if !NETFRAMEWORK
        override
#endif
        void Save(string savepointName) => Run("Save", "SAVEPOINT ", savepointName);

    public
#if !NETFRAMEWORK
        override
#endif
        void Rollback(string savepointName) => Run("Rollback", "ROLLBACK TO ", savepointName);

    public
#if !NETFRAMEWORK
        override
#endif
        void Release(string savepointName) => Run("Release", "RELEASE ", savepointName);

    private void Run(string call, string sql, string name)
    {
        log.Calls.Add((call, name));
        using DbCommand command = connection.Inner.CreateCommand();
        command.Transaction = inner;
        command.CommandText = sql + name;
        command.ExecuteNonQuery();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
