using System.Data;
using IsomerAce.Data;
using IsomerAce.Json;
using Microsoft.Data.Sqlite;
using static IsomerAce.UnitTests.FrontKit;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// <c>Mapper&lt;T&gt;.Stream</c> and <c>StreamAsync</c> over a reader, a sequence, an asynchronous
/// sequence and each kind of input, with the folding of rows that come together.
/// </summary>
public sealed class MapperStreamTests : IDisposable
{
    /// <summary>Lines of text, "Id;Customer;LinesId;LinesProduct", folded as rows are.</summary>
    private sealed class LineTextSource : Source<string>
    {
        private static readonly string[] Columns = ["Id", "Customer", "LinesId", "LinesProduct"];

        public override bool Folds => true;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                int index = Array.FindIndex(Columns, column => string.Equals(column, name, StringComparison.OrdinalIgnoreCase));

                if (index >= 0)
                {
                    return Of<int, string>(static (line, at) => line.Split(';')[at], index, $"Part {index}")
                        .Or<int, int>(static (line, at) => int.Parse(line.Split(';')[at]), index);
                }
            }

            return null;
        }
    }

    private static readonly string[] Lines = ["1;Ada;10;Anvil", "1;Ada;11;Rope", "2;Bob;12;Saw"];

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MapperStreamTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Orders (Id integer primary key, Customer text);
            create table Lines (Id integer primary key, OrderId integer, Product text);
            insert into Orders values (1, 'Ada'), (2, 'Bob');
            insert into Lines values (10, 1, 'Anvil'), (11, 1, 'Rope'), (12, 2, 'Saw');
            """);
    }

    public void Dispose() => _connection.Dispose();

    private SqliteCommand Command(string sql)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    private const string Join = """
        select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct
        from Orders o left join Lines l on l.OrderId = o.Id order by o.Id, l.Id
        """;

    // ---- a reader -----------------------------------------------------------------------------

    [Fact]
    public void AReaderIsStreamedAndFoldedAndStaysOpen()
    {
        using System.Data.Common.DbDataReader reader = Command(Join).ExecuteReader();

        AssertFolded(Mapper<Order>.Stream(reader).ToList());

        Assert.False(reader.IsClosed);
        Assert.False(reader.Read());
    }

    [Fact]
    public void AReaderIsStreamedFromTheRowItIsOn()
    {
        using System.Data.Common.DbDataReader reader = Command("select Id, Product from Lines order by Id").ExecuteReader();
        reader.Read();

        Assert.Equal(["Rope", "Saw"], Mapper<Line>.Stream(reader).Select(line => line.Product));
    }

    [Fact]
    public async Task AReaderIsStreamedAsynchronouslyAndFolded()
    {
        using System.Data.Common.DbDataReader reader = await Command(Join).ExecuteReaderAsync();

        AssertFolded(await Collect(Mapper<Order>.StreamAsync(reader)));
    }

    [Fact]
    public void AnObjectIsHandedOutBeforeTheRowsAfterItAreRead()
    {
        using System.Data.Common.DbDataReader reader = Command(Join).ExecuteReader();

        using IEnumerator<Order> orders = Mapper<Order>.Stream(reader).GetEnumerator();

        Assert.True(orders.MoveNext());

        // The first order is whole once the first row of the second has been read: that row is the reader's current one.
        Assert.Equal(["Anvil", "Rope"], orders.Current.Lines.Select(line => line.Product));
        Assert.Equal(2, reader.GetInt32(0));
    }

    // ---- a sequence ---------------------------------------------------------------------------

    [Fact]
    public void ASequenceOfFlatObjectsIsFolded()
        => AssertFolded(Mapper<Order>.Stream(FlatLines()).ToList());

    [Fact]
    public void ASequenceOfDictionariesIsFolded()
        => AssertFolded(Mapper<Order>.Stream(FlatDictionaries()).ToList());

    [Fact]
    public void ASequenceThatNeedsNoFoldingGivesAnObjectForEachItem()
    {
        List<Line> lines = Mapper<Line>.Stream(new[] { new { Id = 1, Product = "a" }, new { Id = 2, Product = "b" } }).ToList();

        Assert.Equal([(1, "a"), (2, "b")], lines.Select(line => (line.Id, line.Product)));
    }

    [Fact]
    public void ASequenceIsReadWhenItIsEnumeratedAndNotBefore()
    {
        int read = 0;

        IEnumerable<FlatLine> Counted()
        {
            foreach (FlatLine row in FlatLines())
            {
                read++;
                yield return row;
            }
        }

        IEnumerable<Order> orders = Mapper<Order>.Stream(Counted());

        Assert.Equal(0, read);

        using IEnumerator<Order> each = orders.GetEnumerator();
        each.MoveNext();

        // The first order is handed out when the first row of the next one has been read: three rows, not all.
        Assert.Equal(3, read);
        Assert.Equal(2, each.Current.Lines.Count);
    }

    [Fact]
    public void RowsThatDoNotComeTogetherAreAFailureAtTheRowThatReturns()
    {
        FlatLine[] apart = [FlatLines()[0], FlatLines()[2], FlatLines()[1]];
        List<Order> handedOut = [];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (Order order in Mapper<Order>.Stream(apart))
            {
                handedOut.Add(order);
            }
        });

        Assert.Equal(2, handedOut.Count);
        Assert.Contains("1", error.Message);

        // MapAll takes the rows in any order.
        AssertFolded(Mapper<Order>.MapAll(apart));
    }

    [Fact]
    public void ANullSequenceIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper<Order>.Stream((IEnumerable<FlatLine>)null!));
        Assert.Throws<ArgumentNullException>(() => Mapper<Order>.StreamAsync((IEnumerable<FlatLine>)null!));
    }

    [Fact]
    public void ASingleObjectIsNotAStream()
        => Assert.Throws<InvalidOperationException>(() => Mapper<Order>.Stream(FlatLines()[0]));

    // ---- rows of a table ----------------------------------------------------------------------

    private static DataTable OrdersTable()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Customer", typeof(string));
        table.Columns.Add("LinesId", typeof(int));
        table.Columns.Add("LinesProduct", typeof(string));
        table.Rows.Add(1, "Ada", 10, "Anvil");
        table.Rows.Add(1, "Ada", 11, "Rope");
        table.Rows.Add(2, "Bob", 12, "Saw");
        return table;
    }

    [Fact]
    public void AListOfRowsIsStreamedAndFoldedAsMapAllFoldsIt()
    {
        List<DataRow> rows = [.. OrdersTable().Rows.Cast<DataRow>()];

        AssertFolded(Mapper<Order>.MapAll(rows));
        AssertFolded(Mapper<Order>.Stream(rows).ToList());
    }

    [Fact]
    public void ACollectionThatDoesNotSayItHoldsRowsIsStreamedAndFoldedToo()
    {
        System.Collections.ArrayList rows = new(OrdersTable().Rows);

        AssertFolded(Mapper<Order>.MapAll(rows));
        AssertFolded(Mapper<Order>.Stream(rows).ToList());
    }

    [Fact]
    public async Task AListOfRowsIsFoldedByStreamAsyncToo()
        => AssertFolded(await Collect(Mapper<Order>.StreamAsync(OrdersTable().Rows.Cast<DataRow>().ToList())));

    [Fact]
    public void RowsOfAnotherTableBeginAnewAsInMapAll()
    {
        DataTable first = OrdersTable();
        DataTable second = OrdersTable();
        second.Rows.RemoveAt(2);
        List<DataRow> rows = [.. first.Rows.Cast<DataRow>(), .. second.Rows.Cast<DataRow>()];

        List<Order> streamed = Mapper<Order>.Stream(rows).ToList();

        Assert.Equal([1, 2, 1], streamed.Select(order => order.Id));
        Assert.Equal([2, 1, 2], streamed.Select(order => order.Lines.Count));
        Assert.Equal(Mapper<Order>.MapAll(rows).Select(order => (order.Id, order.Lines.Count)), streamed.Select(order => (order.Id, order.Lines.Count)));
    }

    [Fact]
    public void RowsOfAListThatDoNotComeTogetherAreAFailure()
    {
        DataTable table = OrdersTable();
        table.Rows.Add(1, "Ada", 13, "Nail");
        List<DataRow> rows = [.. table.Rows.Cast<DataRow>()];

        Assert.Throws<InvalidOperationException>(() => Mapper<Order>.Stream(rows).ToList());
    }

    [Fact]
    public void AListOfRowsForATargetThatDoesNotFoldGivesAnObjectForEachRow()
        => Assert.Equal([1, 1, 2], Mapper<Line>.Stream(OrdersTable().Rows.Cast<DataRow>().ToList()).Select(line => line.Id));

    // ---- an asynchronous sequence -------------------------------------------------------------

    [Fact]
    public async Task AnAsynchronousSequenceIsReadByStreamAsyncAndTheOtherCallsSaySo()
    {
        IAsyncEnumerable<FlatLine> lines = Async(FlatLines());
        const string Message = "IAsyncEnumerable<FlatLine> is read without blocking. Use StreamAsync.";

        Assert.Equal(Message, Assert.Throws<InvalidOperationException>(() => Mapper<Order>.MapAll(lines)).Message);
        Assert.Equal(Message, (await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper<Order>.MapAllAsync(lines))).Message);
        Assert.Equal(Message, Assert.Throws<InvalidOperationException>(() => Mapper<Order>.Stream(lines)).Message);
        Assert.EndsWith(" is read without blocking. Use StreamAsync.", Assert.Throws<InvalidOperationException>(() => Mapper<Order>.MapAll<object>(lines)).Message);
    }

    [Fact]
    public async Task AnAsynchronousSequenceIsStreamedAndFolded()
        => AssertFolded(await Collect(Mapper<Order>.StreamAsync(Async(FlatLines()))));

    [Fact]
    public async Task AnAsynchronousSequenceOfDictionariesIsFolded()
        => AssertFolded(await Collect(Mapper<Order>.StreamAsync(Async(FlatDictionaries()))));

    [Fact]
    public async Task AnAsynchronousSequenceIsStoppedByTheToken()
    {
        using CancellationTokenSource cancel = new();
        int handedOut = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (Line line in Mapper<Line>.StreamAsync(Async(Enumerable.Range(1, 100).Select(id => new Line { Id = id })), cancel.Token))
            {
                handedOut++;

                if (handedOut == 3)
                {
                    cancel.Cancel();
                }
            }
        });

        Assert.Equal(3, handedOut);
    }

    [Fact]
    public async Task ASequenceInMemoryIsHandedOutByStreamAsyncToo()
        => AssertFolded(await Collect(Mapper<Order>.StreamAsync(FlatLines())));

    // ---- inputs -------------------------------------------------------------------------------

    [Fact]
    public void ACsvFileIsStreamedAndFolded()
    {
        string path = TempFile(OrdersCsv);

        try
        {
            AssertFolded(Mapper<Order>.Stream(Csv.File(path)).ToList());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ACsvStreamIsStreamedAndFoldedWithoutAnySynchronousRead()
    {
        WatchedStream stream = new(Utf8(OrdersCsv).ToArray());

        AssertFolded(await Collect(Mapper<Order>.StreamAsync(Csv.From(stream))));

        Assert.Equal(0, stream.SynchronousReads);
        Assert.True(stream.Disposed);
    }

    [Fact]
    public void JsonElementsAreStreamedFromTextBytesAndAStream()
    {
        const string text = """[{"id":1,"customer":"Ada","lines":[{"id":10,"product":"Anvil"}]},{"id":2,"customer":"Bob","lines":[]}]""";

        Assert.Equal([1, 2], Mapper<Order>.Stream(Json.From(text)).Select(order => order.Id));
        Assert.Equal([1, 2], Mapper<Order>.Stream(Json.From(Utf8(text).ToArray())).Select(order => order.Id));
        Assert.Equal([1, 2], Mapper<Order>.Stream(Json.From(Utf8(text))).Select(order => order.Id));
        Assert.Equal(["Anvil"], Mapper<Order>.Stream(Json.From(text)).First().Lines.Select(line => line.Product));
    }

    [Fact]
    public async Task JsonElementsAreStreamedWithoutBlockingFromAStream()
    {
        WatchedStream stream = new(Utf8("""[{"id":1},{"id":2},{"id":3}]""").ToArray());

        List<Order> orders = await Collect(Mapper<Order>.StreamAsync(Json.From(stream)));

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal(0, stream.SynchronousReads);
    }

    [Fact]
    public async Task JsonElementsInMemoryAreStreamedAsynchronouslyToo()
        => Assert.Equal([1, 2], (await Collect(Mapper<Order>.StreamAsync(Json.From("""[{"id":1},{"id":2}]""")))).Select(order => order.Id));

    [Fact]
    public void AnArrayInAStreamIsHandedOutBeforeTheStreamEnds()
    {
        // The stream gives the first element and then fails: the first object has been handed out by then.
        FailingAfter stream = new("""[{"id":1},{"id":2},""");

        using IEnumerator<Order> orders = Mapper<Order>.Stream(Json.From(stream)).GetEnumerator();

        Assert.True(orders.MoveNext());
        Assert.Equal(1, orders.Current.Id);
    }

    [Fact]
    public void ALineOfASourceIsStreamedAndFoldedThroughItems()
        => AssertFolded(Mapper<Order>.Stream(new LineTextSource().Items(Lines)).ToList());

    [Fact]
    public async Task TheLinesOfASourceAreStreamedAndFoldedAsynchronouslyToo()
        => AssertFolded(await Collect(Mapper<Order>.StreamAsync(new LineTextSource().Items(Lines))));

    [Fact]
    public void ACsvFileThatIsNotFolded_GivesAnObjectForEachRow()
    {
        string path = TempFile("Id,Product\n1,a\n2,b\n");

        try
        {
            Assert.Equal(["a", "b"], Mapper<Line>.Stream(Csv.File(path)).Select(line => line.Product));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A stream that gives its text and then fails: what has been read is all there is.</summary>
    private sealed class FailingAfter(string text) : Stream
    {
        private readonly MemoryStream _inner = new(new System.Text.UTF8Encoding(false).GetBytes(text));

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = _inner.Read(buffer, offset, count);
            return read == 0 ? throw new IOException("The stream failed.") : read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
