using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Data.Common;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Bulk insert in a caller's transaction, on a provider the library does not
/// know. A transaction with public Save, Rollback and Release that take a name
/// gets a savepoint (on .NET Framework they are found by reflection, elsewhere
/// the base class's members call them); one without leaves the rows written
/// before a failure in the transaction.
/// </summary>
public sealed class SavepointTests : IDisposable
{
    private sealed class Item
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private readonly SqliteConnection _real = new("Data Source=:memory:");

    private readonly SavepointLog _log = new();

    public SavepointTests()
    {
        _real.Open();
        Execute("create table Item (Id integer primary key, Name text not null)");
    }

    public void Dispose() => _real.Dispose();

    private SavepointConnection Provider(bool savepoints) => new(_real, _log, savepoints);

    private void Execute(string sql)
    {
        using SqliteCommand command = _real.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Execute(DbConnection connection, DbTransaction transaction, string sql)
    {
        using DbCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private List<int> Ids()
    {
        using SqliteCommand command = _real.CreateCommand();
        command.CommandText = "select Id from Item order by Id";
        using SqliteDataReader reader = command.ExecuteReader();
        List<int> ids = [];
        while (reader.Read())
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    private static List<Item> Good() => [new() { Id = 1, Name = "a" }, new() { Id = 2, Name = "b" }, new() { Id = 3, Name = "c" }];

    // The third row has the key of the second: the write fails half way.
    private static List<Item> Bad() => [new() { Id = 1, Name = "a" }, new() { Id = 2, Name = "b" }, new() { Id = 2, Name = "again" }];

    [Fact]
    public void AFailedInsertGoesBackToTheSavepointAndKeepsTheCallersEarlierRow()
    {
        using SavepointConnection connection = Provider(savepoints: true);
        using DbTransaction transaction = connection.BeginTransaction();
        Execute(connection, transaction, "insert into Item values (100, 'earlier')");

        Assert.ThrowsAny<Exception>(() => connection.BulkInsert("Item", Bad(), transaction));
        transaction.Commit();

        Assert.Equal([100], Ids());
        Assert.Equal(["Save", "Rollback"], _log.Calls.Select(call => call.Call));
        Assert.Equal(_log.Calls[0].Name, _log.Calls[1].Name);
    }

    [Fact]
    public async Task AFailedAsyncInsertGoesBackToTheSavepointAndKeepsTheCallersEarlierRow()
    {
        using SavepointConnection connection = Provider(savepoints: true);
        using DbTransaction transaction = connection.BeginTransaction();
        Execute(connection, transaction, "insert into Item values (100, 'earlier')");

        await Assert.ThrowsAnyAsync<Exception>(() => connection.BulkInsertAsync("Item", Bad(), transaction));
        transaction.Commit();

        Assert.Equal([100], Ids());
        Assert.Equal(["Save", "Rollback"], _log.Calls.Select(call => call.Call));
        Assert.Equal(_log.Calls[0].Name, _log.Calls[1].Name);
    }

    [Fact]
    public void ASuccessfulInsertSetsASavepointAndReleasesIt()
    {
        using SavepointConnection connection = Provider(savepoints: true);
        using DbTransaction transaction = connection.BeginTransaction();
        Execute(connection, transaction, "insert into Item values (100, 'earlier')");

        Assert.Equal(3, connection.BulkInsert("Item", Good(), transaction));
        transaction.Commit();

        Assert.Equal([1, 2, 3, 100], Ids());
        Assert.Equal(["Save", "Release"], _log.Calls.Select(call => call.Call));
        Assert.Equal(_log.Calls[0].Name, _log.Calls[1].Name);
    }

    [Fact]
    public async Task ASuccessfulAsyncInsertSetsASavepointAndReleasesIt()
    {
        using SavepointConnection connection = Provider(savepoints: true);
        using DbTransaction transaction = connection.BeginTransaction();

        Assert.Equal(3, await connection.BulkInsertAsync("Item", Good(), transaction));
        transaction.Commit();

        Assert.Equal([1, 2, 3], Ids());
        Assert.Equal(["Save", "Release"], _log.Calls.Select(call => call.Call));
    }

    [Fact]
    public void ATransactionWithoutSavepointsKeepsTheRowsWrittenBeforeTheFailure()
    {
        using SavepointConnection connection = Provider(savepoints: false);
        using DbTransaction transaction = connection.BeginTransaction();
        Execute(connection, transaction, "insert into Item values (100, 'earlier')");

        Assert.ThrowsAny<Exception>(() => connection.BulkInsert("Item", Bad(), transaction));

        // The transaction is usable and holds the earlier row and the rows written before the failure; the caller rolls it back.
        Assert.Empty(_log.Calls);
        Execute(connection, transaction, "insert into Item values (101, 'after')");
        transaction.Commit();
        Assert.Equal([1, 2, 100, 101], Ids());
    }

    [Fact]
    public void ATransactionWithoutSavepointsRollsBackAsAWhole()
    {
        using SavepointConnection connection = Provider(savepoints: false);
        using (DbTransaction transaction = connection.BeginTransaction())
        {
            Assert.Equal(3, connection.BulkInsert("Item", Good(), transaction));
            Assert.ThrowsAny<Exception>(() => connection.BulkInsert("Item", Bad(), transaction));
            transaction.Rollback();
        }

        Assert.Empty(Ids());
        Assert.Empty(_log.Calls);
    }
}
