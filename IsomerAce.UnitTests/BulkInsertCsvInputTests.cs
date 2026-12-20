using IsomerAce.Data;
using Microsoft.Data.Sqlite;
using static IsomerAce.UnitTests.FrontKit;

namespace IsomerAce.UnitTests;

/// <summary><c>BulkInsert</c> and <c>BulkInsertAsync</c> of a CSV input: the call opens it and closes it.</summary>
public sealed class BulkInsertCsvInputTests : IDisposable
{
    private const string Products = "Id,Name,Price\n1,Anvil,12.5\n2,Rope,3\n3,Saw,8.25\n";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    private readonly List<string> _files = [];

    public BulkInsertCsvInputTests()
    {
        _connection.Open();
        _connection.Execute("create table Product (Id integer primary key, Name text not null, Price real not null)");
    }

    public void Dispose()
    {
        _connection.Dispose();

        foreach (string path in _files)
        {
            File.Delete(path);
        }
    }

    private string Temp(string text)
    {
        string path = TempFile(text);
        _files.Add(path);
        return path;
    }

    private List<string> Names() => [.. _connection.Query<string>("select Name from Product order by Id")];

    [Fact]
    public void AFileIsCopiedIntoATableAndClosed()
    {
        string path = Temp(Products);

        long written = _connection.BulkInsert("Product", Csv.File(path));

        Assert.Equal(3, written);
        Assert.Equal(["Anvil", "Rope", "Saw"], Names());
        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AFileIsCopiedAsynchronouslyAndClosed()
    {
        string path = Temp(Products);

        long written = await _connection.BulkInsertAsync("Product", Csv.File(path));

        Assert.Equal(3, written);
        Assert.Equal(["Anvil", "Rope", "Saw"], Names());
        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileIsClosedWhenTheInsertFails()
    {
        string path = Temp("Id,Name,Price\n1,Anvil,12.5\n2,Rope,not a number\n");

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Product", Csv.File(path)));

        Assert.True(IsClosed(path));
        Assert.Empty(Names());
    }

    [Fact]
    public async Task AFileIsClosedWhenTheAsynchronousInsertIsCancelled()
    {
        string path = Temp(Products);
        using CancellationTokenSource cancel = new();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _connection.BulkInsertAsync("Product", Csv.File(path), cancellationToken: cancel.Token));

        Assert.True(IsClosed(path));
        Assert.Empty(Names());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStreamIsClosedByTheCallUnlessItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(Products).ToArray());

        Assert.Equal(3, _connection.BulkInsert("Product", Csv.From(stream, leaveOpen: leaveOpen)));

        Assert.Equal(!leaveOpen, stream.Disposed);
        Assert.Equal(3, Names().Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStreamIsReadWithoutBlockingAndClosedUnlessItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(Products).ToArray());

        Assert.Equal(3, await _connection.BulkInsertAsync("Product", Csv.From(stream, leaveOpen: leaveOpen)));

        Assert.Equal(!leaveOpen, stream.Disposed);
        Assert.Equal(0, stream.SynchronousReads);
    }

    [Fact]
    public void ACsvInputTakesTheOptionsItWasGiven()
    {
        string path = Temp("1;Anvil;12.5\n2;Rope;3\n");
        CsvOptions options = new() { Delimiter = ';', HasHeader = false, Columns = ["Id", "Name", "Price"] };

        Assert.Equal(2, _connection.BulkInsert("Product", Csv.File(path, options)));
        Assert.Equal(["Anvil", "Rope"], Names());
    }

    [Fact]
    public void ATransactionOfTheCallersIsUsed()
    {
        string path = Temp(Products);

        using (SqliteTransaction transaction = _connection.BeginTransaction())
        {
            _connection.BulkInsert("Product", Csv.File(path), transaction);
            transaction.Rollback();
        }

        Assert.Empty(Names());
    }

    [Fact]
    public void ACsvInputAndTheReaderItOpensGiveTheSameRows()
    {
        string path = Temp(Products);

        using (CsvReader reader = Csv.File(path).Open())
        {
            _connection.BulkInsert("Product", reader);
        }

        List<string> viaReader = Names();
        _connection.Execute("delete from Product");

        _connection.BulkInsert("Product", Csv.File(path));

        Assert.Equal(viaReader, Names());
    }
}
