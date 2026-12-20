using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Text;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace IsomerAce.UnitTests;

/// <summary>
/// Rows folded as they are read: an unbuffered query and a CSV file hand out
/// each parent when the rows of the next one begin.
/// </summary>
public sealed partial class FoldStreamTests : IDisposable
{
    // ---- models -----------------------------------------------------------------------------

    private sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }
    }

    private sealed class Deep
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public List<DeepLine> Lines { get; set; } = [];
    }

    private sealed class DeepLine
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public List<Part> Parts { get; set; } = [];
    }

    private sealed class Part
    {
        public int Id { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Till
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public List<DeepLine> Lines { get; set; } = [];

        public List<Payment> Payments { get; set; } = [];
    }

    private sealed class Payment
    {
        public int Id { get; set; }

        public int Amount { get; set; }
    }

    private sealed record OrderRecord(int Id, string? Customer, List<Line> Lines);

    private sealed record Basket(int Id, List<Line> Lines);

    private sealed class Mark
    {
        public int Id { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Grid
    {
        [Key]
        public int Row { get; set; }

        [Key]
        public int Col { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Named
    {
        [Key]
        public string? Name { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Optional
    {
        public int? Id { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    // ---- set-up -----------------------------------------------------------------------------

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public FoldStreamTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Orders (Id integer primary key, Customer text);
            create table Lines (Id integer primary key, OrderId integer, Product text);
            create table Parts (Id integer primary key, LineId integer, Label text);
            create table Payments (Id integer primary key, OrderId integer, Amount integer);
            insert into Orders values (1, 'Ada'), (2, 'Bo'), (3, 'Cy'), (4, 'Di');
            insert into Lines values (10, 1, 'nut'), (11, 1, 'bolt'), (12, 2, 'gear'), (13, 4, 'cog'), (14, 4, 'pin');
            insert into Parts values (100, 10, 'a'), (101, 10, 'b'), (102, 11, 'c'), (103, 13, 'd'), (104, 13, 'e'), (105, 13, 'f');
            insert into Payments values (200, 1, 5), (201, 1, 6), (202, 4, 7);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private const string OrderRows = """
        select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct
        from Orders o left join Lines l on l.OrderId = o.Id
        """;

    private const string DeepRows = """
        select o.Id, o.Customer as Name, l.Id as LinesId, l.Product as LinesProduct, p.Id as LinesPartsId, p.Label as LinesPartsLabel
        from Orders o left join Lines l on l.OrderId = o.Id left join Parts p on p.LineId = l.Id
        """;

    private const string TillRows = """
        select o.Id, o.Customer as Name, l.Id as LinesId, l.Product as LinesProduct,
               p.Id as LinesPartsId, p.Label as LinesPartsLabel, y.Id as PaymentsId, y.Amount as PaymentsAmount
        from Orders o left join Lines l on l.OrderId = o.Id left join Parts p on p.LineId = l.Id
        left join Payments y on y.OrderId = o.Id
        """;

    private static string Lines(IEnumerable<Line> lines) => string.Join(",", lines.Select(line => $"{line.Id}:{line.Product}"));

    private static string Shape(Order order) => $"{order.Id}/{order.Customer}[{Lines(order.Lines)}]";

    private static string Shape(OrderRecord order) => $"{order.Id}/{order.Customer}[{Lines(order.Lines)}]";

    private static string Shape(Basket basket) => $"{basket.Id}[{Lines(basket.Lines)}]";

    private static string Shape(DeepLine line)
        => $"{line.Id}:{line.Product}<{string.Join(",", line.Parts.Select(part => $"{part.Id}:{part.Label}"))}>";

    private static string Shape(Deep deep) => $"{deep.Id}/{deep.Name}[{string.Join(";", deep.Lines.Select(Shape))}]";

    private static string Shape(Till till)
        => $"{till.Id}/{till.Name}[{string.Join(";", till.Lines.Select(Shape))}]"
            + $"({string.Join(",", till.Payments.Select(payment => $"{payment.Id}:{payment.Amount}"))})";

    private void SameAsBuffered<T>(string sql, Func<T, string> shape, int expectedCount)
    {
        List<string> buffered = [.. _connection.Query<T>(sql).Select(shape)];
        List<string> streamed = [.. _connection.QueryUnbuffered<T>(sql).Select(shape)];

        Assert.Equal(expectedCount, buffered.Count);
        Assert.Equal(buffered, streamed);
    }

    private static async Task<List<T>> Collect<T>(IAsyncEnumerable<T> source)
    {
        List<T> all = [];

        await foreach (T item in source)
        {
            all.Add(item);
        }

        return all;
    }

    private static MemoryStream Text(string text) => new(new UTF8Encoding(false).GetBytes(text));

    // ---- (a) the same as the buffered fold --------------------------------------------------

    [Fact]
    public void OneCollectionStreamsAsItIsFolded()
    {
        SameAsBuffered<Order>(OrderRows + " order by o.Id, l.Id", Shape, 4);

        Assert.Equal(
            ["1/Ada[10:nut,11:bolt]", "2/Bo[12:gear]", "3/Cy[]", "4/Di[13:cog,14:pin]"],
            _connection.QueryUnbuffered<Order>(OrderRows + " order by o.Id, l.Id").Select(Shape));
    }

    [Fact]
    public void ACollectionInsideACollectionStreams()
    {
        SameAsBuffered<Deep>(DeepRows + " order by o.Id, l.Id, p.Id", Shape, 4);

        Assert.Equal(
            "4/Di[13:cog<103:d,104:e,105:f>;14:pin<>]",
            Shape(_connection.QueryUnbuffered<Deep>(DeepRows + " order by o.Id, l.Id, p.Id").Last()));
    }

    [Fact]
    public void TwoCollectionsBesideEachOtherStream()
    {
        SameAsBuffered<Till>(TillRows + " order by o.Id, l.Id, p.Id, y.Id", Shape, 4);

        Assert.Equal(
            "1/Ada[10:nut<100:a,101:b>;11:bolt<102:c>](200:5,201:6)",
            Shape(_connection.QueryUnbuffered<Till>(TillRows + " order by o.Id, l.Id, p.Id, y.Id").First()));
    }

    [Fact]
    public void ARecordParentStreams()
    {
        SameAsBuffered<OrderRecord>(OrderRows + " order by o.Id, l.Id", Shape, 4);
    }

    [Fact]
    public void AParentWhoseCollectionGoesToItsConstructorStreams()
    {
        const string sql = "select o.Id, l.Id as LinesId, l.Product as LinesProduct from Orders o left join Lines l on l.OrderId = o.Id order by o.Id, l.Id";

        SameAsBuffered<Basket>(sql, Shape, 4);
    }

    [Fact]
    public async Task TheAsynchronousFormGivesTheSameParents()
    {
        const string sql = TillRows + " order by o.Id, l.Id, p.Id, y.Id";

        List<string> streamed = [.. (await Collect(_connection.QueryUnbufferedAsync<Till>(sql))).Select(Shape)];

        Assert.Equal([.. _connection.Query<Till>(sql).Select(Shape)], streamed);
        Assert.Equal(4, streamed.Count);
    }

    // ---- (b) randomised ---------------------------------------------------------------------

    private sealed record FlatRow(
        long Seq, int Id, string Name, int? LinesId, string? LinesProduct, int? LinesPartsId, string? LinesPartsLabel,
        int? PaymentsId, int? PaymentsAmount);

    [Fact]
    public void RandomJoinsStreamAsTheyAreFolded()
    {
        _connection.Execute("""
            create table Flat (Seq integer primary key, Id integer, Name text, LinesId integer, LinesProduct text,
                LinesPartsId integer, LinesPartsLabel text, PaymentsId integer, PaymentsAmount integer)
            """);

        int streamedParents = 0;

        for (int seed = 1; seed <= 200; seed++)
        {
            _connection.Execute("delete from Flat");
            Random random = new(seed);
            List<FlatRow> rows = Generate(random);

            _connection.Execute("""
                insert into Flat values (@Seq, @Id, @Name, @LinesId, @LinesProduct, @LinesPartsId, @LinesPartsLabel, @PaymentsId, @PaymentsAmount)
                """, rows);

            const string sql = """
                select Id, Name, LinesId, LinesProduct, LinesPartsId, LinesPartsLabel, PaymentsId, PaymentsAmount from Flat order by Seq
                """;

            List<string> buffered = [.. _connection.Query<Till>(sql).Select(Shape)];
            List<string> streamed = [.. _connection.QueryUnbuffered<Till>(sql).Select(Shape)];

            Assert.True(buffered.SequenceEqual(streamed), $"seed {seed}: {string.Join("|", buffered)} / {string.Join("|", streamed)}");
            Assert.Equal(rows.Select(row => row.Id).Distinct().Count(), streamed.Count);
            Assert.True(Expected(rows).SequenceEqual(streamed), $"seed {seed}: {string.Join("|", Expected(rows))} / {string.Join("|", streamed)}");
            Assert.True(Expected(rows).SequenceEqual(buffered), $"seed {seed} (buffered): {string.Join("|", Expected(rows))} / {string.Join("|", buffered)}");
            streamedParents += streamed.Count;
        }

        Assert.True(streamedParents > 200);
    }

    /// <summary>The rows of a join of up to eight parents, each group's rows in a random order, the groups in a random order.</summary>
    private static List<FlatRow> Generate(Random random)
    {
        int[] ids = [.. Enumerable.Range(1, 10_000).OrderBy(_ => random.Next()).Take(random.Next(0, 9))];
        List<List<FlatRow>> groups = [];

        foreach (int id in ids)
        {
            string name = $"p{id}";
            List<(int? Line, string? Product, int? Part, string? Label)> lineRows = [];

            // Child ids come from a small range for every parent, so that neighbours share them.
            foreach (int line in Enumerable.Range(1, 5).OrderBy(_ => random.Next()).Take(random.Next(0, 5)))
            {
                int[] parts = [.. Enumerable.Range(1, 5).OrderBy(_ => random.Next()).Take(random.Next(0, 4))];

                if (parts.Length == 0)
                {
                    lineRows.Add((line, $"l{id}.{line}", null, null));
                }

                foreach (int part in parts)
                {
                    lineRows.Add((line, $"l{id}.{line}", part, $"t{id}.{line}.{part}"));
                }
            }

            if (lineRows.Count == 0)
            {
                lineRows.Add((null, null, null, null));
            }

            List<(int? Payment, int? Amount)> payments = [];

            foreach (int payment in Enumerable.Range(1, 5).OrderBy(_ => random.Next()).Take(random.Next(0, 4)))
            {
                payments.Add((payment, payment * 3 + id));
            }

            if (payments.Count == 0)
            {
                payments.Add((null, null));
            }

            List<FlatRow> group = [];

            foreach (var line in lineRows)
            {
                foreach (var payment in payments)
                {
                    group.Add(new FlatRow(0, id, name, line.Line, line.Product, line.Part, line.Label, payment.Payment, payment.Amount));
                }
            }

            groups.Add([.. group.OrderBy(_ => random.Next())]);
        }

        long seq = 0;

        return [.. groups.OrderBy(_ => random.Next()).SelectMany(group => group).Select(row => row with { Seq = ++seq })];
    }

    /// <summary>
    /// What the rows hold, worked out from the rows alone: parents, lines, parts and payments
    /// in the order in which each first appears.
    /// </summary>
    private static List<string> Expected(List<FlatRow> rows)
    {
        List<string> shapes = [];

        foreach (IGrouping<int, FlatRow> parent in rows.GroupBy(row => row.Id))
        {
            string lines = string.Join(";", parent.Where(row => row.LinesId != null).GroupBy(row => row.LinesId!.Value).Select(line =>
                $"{line.Key}:{line.First().LinesProduct}<"
                + string.Join(",", line.Where(row => row.LinesPartsId != null).GroupBy(row => row.LinesPartsId!.Value)
                    .Select(part => $"{part.Key}:{part.First().LinesPartsLabel}")) + ">"));

            string payments = string.Join(",", parent.Where(row => row.PaymentsId != null).GroupBy(row => row.PaymentsId!.Value)
                .Select(payment => $"{payment.Key}:{payment.First().PaymentsAmount}"));

            shapes.Add($"{parent.Key}/{parent.First().Name}[{lines}]({payments})");
        }

        return shapes;
    }

    // ---- (c) keys that go up and down -------------------------------------------------------

    [Fact]
    public void KeysNeedNotRiseButTheirRowsMustComeTogether()
    {
        _connection.Execute("""
            create table Seq (N integer primary key, Id integer, LinesId integer, LinesProduct text);
            insert into Seq values (1, 5, 50, 'a'), (2, 5, 51, 'b'), (3, 1, 10, 'c'), (4, 9, 90, 'd'), (5, 9, 91, 'e'),
                (6, 3, null, null), (7, 12, 120, 'f'), (8, 12, 121, 'g');
            """);

        List<Order> orders = [.. _connection.QueryUnbuffered<Order>("select Id, null as Customer, LinesId, LinesProduct from Seq order by N")];

        Assert.Equal(["5/[50:a,51:b]", "1/[10:c]", "9/[90:d,91:e]", "3/[]", "12/[120:f,121:g]"], orders.Select(Shape));
    }

    [Fact]
    public void TheRowsOfAParentMayComeInAnyOrderAmongThemselves()
    {
        const string sql = DeepRows + " order by o.Id, p.Id desc, l.Id desc";

        SameAsBuffered<Deep>(sql, Shape, 4);
    }

    // ---- (d) rows that come apart -----------------------------------------------------------

    private const string Apart = """
        select 1 as Id, 'x' as Customer, 10 as LinesId, 'a' as LinesProduct
        union all select 1, 'x', 11, 'b'
        union all select 2, 'y', 12, 'c'
        union all select 1, 'x', 13, 'd'
        union all select 3, 'z', 14, 'e'
        """;

    [Fact]
    public void AParentWhoseRowsComeApartIsAnErrorAtThatRow()
    {
        List<Order> got = [];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (Order order in _connection.QueryUnbuffered<Order>(Apart))
            {
                got.Add(order);
            }
        });

        Assert.Equal(["1/x[10:a,11:b]", "2/y[12:c]"], got.Select(Shape));
        Assert.Equal(
            "The rows of Order 1 do not come together: an Order is handed out when its rows end, and this one had been handed out. "
            + "Order the rows so that those of each Order follow one another, or read them all before folding.",
            error.Message);
        Assert.Contains("Order 1", error.Message);
    }

    [Fact]
    public async Task TheAsynchronousFormRefusesRowsThatComeApartToo()
    {
        List<Order> got = [];

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (Order order in _connection.QueryUnbufferedAsync<Order>(Apart))
            {
                got.Add(order);
            }
        });

        Assert.Equal([1, 2], got.Select(order => order.Id));
        Assert.Contains("Order 1", error.Message);
    }

    [Fact]
    public void NoParentIsHandedOutTwice()
    {
        List<int> ids = [];

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (Order order in _connection.QueryUnbuffered<Order>(Apart))
            {
                ids.Add(order.Id);
            }
        });

        Assert.Equal(ids.Distinct(), ids);
    }

    // ---- (e) lazy ---------------------------------------------------------------------------

    /// <summary>A stream that counts the bytes it hands out.</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        public long Handed { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

#if !NETFRAMEWORK
        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => Count(await inner.ReadAsync(buffer, cancellationToken));
#else
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Count(await inner.ReadAsync(buffer, offset, count, cancellationToken));
#endif

        private int Count(int read)
        {
            Handed += read;
            return read;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] BigOrders(int parents)
    {
        StringBuilder text = new("Id,Customer,LinesId,LinesProduct\n");

        for (int i = 1; i <= parents; i++)
        {
            text.Append(i).Append(",customer ").Append(i).Append(',').Append(i * 10).Append(",product ").Append(i).Append('\n');
            text.Append(i).Append(",customer ").Append(i).Append(',').Append(i * 10 + 1).Append(",product ").Append(i).Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }

    [Fact]
    public void TheFirstParentArrivesBeforeTheFileIsRead()
    {
        byte[] bytes = BigOrders(40_000);
        CountingStream stream = new(new MemoryStream(bytes));
        Assert.True(bytes.Length > 1_000_000);

        using IEnumerator<Order> orders = Mapper<Order>.Stream(Csv.From(stream)).GetEnumerator();

        Assert.True(orders.MoveNext());
        Assert.Equal(1, orders.Current.Id);
        Assert.Equal(2, orders.Current.Lines.Count);
        Assert.True(stream.Handed < bytes.Length / 2, $"{stream.Handed} of {bytes.Length} bytes read");

        long afterFirst = stream.Handed;
        Assert.True(orders.MoveNext());
        Assert.Equal(2, orders.Current.Id);
        Assert.True(stream.Handed >= afterFirst);
    }

    [Fact]
    public async Task TheAsynchronousFormIsLazyToo()
    {
        byte[] bytes = BigOrders(40_000);
        CountingStream stream = new(new MemoryStream(bytes));

        await using IAsyncEnumerator<Order> orders = Mapper<Order>.StreamAsync(Csv.From(stream)).GetAsyncEnumerator();

        Assert.True(await orders.MoveNextAsync());
        Assert.Equal(1, orders.Current.Id);
        Assert.True(stream.Handed < bytes.Length / 2);
    }

    [Fact]
    public void TheFirstParentOfAQueryArrivesBeforeTheLastRowIsRead()
    {
        // A parent is handed out when the next one's first row has been read: not at the end.
        using IEnumerator<Order> orders = _connection.QueryUnbuffered<Order>(OrderRows + " order by o.Id, l.Id").GetEnumerator();

        Assert.True(orders.MoveNext());
        Assert.Equal([10, 11], orders.Current.Lines.Select(line => line.Id));
    }

    // ---- (f) memory -------------------------------------------------------------------------

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Remember(List<WeakReference> weak, Deep deep)
    {
        weak.Add(new WeakReference(deep));
        weak.Add(new WeakReference(deep.Lines[0]));
        weak.Add(new WeakReference(deep.Lines[0].Parts[0]));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool AllGone(List<WeakReference> weak)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        return weak.All(reference => !reference.IsAlive);
    }

    [Fact]
    public void AParentHandedOutCanBeCollectedWhileTheStreamRuns()
    {
        StringBuilder text = new("Id,Name,LinesId,LinesProduct,LinesPartsId,LinesPartsLabel\n");

        for (int i = 1; i <= 5000; i++)
        {
            for (int line = 1; line <= 2; line++)
            {
                for (int part = 1; part <= 2; part++)
                {
                    text.Append($"{i},n{i},{i * 10 + line},p{line},{i * 100 + line * 10 + part},t{part}\n");
                }
            }
        }

        List<WeakReference> weak = [];
        int count = 0;
        bool gone = false;

        foreach (Deep deep in Mapper<Deep>.Stream(Csv.From(Text(text.ToString()))))
        {
            if (count < 100)
            {
                Remember(weak, deep);
            }

            count++;

            if (count == 3000)
            {
                gone = AllGone(weak);
            }
        }

        Assert.Equal(5000, count);
        Assert.Equal(300, weak.Count);
        Assert.True(gone, "a parent that was handed out is still held by the run");
    }

    // ---- (g) null keys, empty, one -----------------------------------------------------------

    [Fact]
    public void RowsWithoutAKeyAreSkipped()
    {
        List<Order> orders = [.. _connection.QueryUnbuffered<Order>(
            "select nullif(o.Id, 2) as Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct from Orders o left join Lines l on l.OrderId = o.Id order by o.Id, l.Id")];

        Assert.Equal(["1/Ada[10:nut,11:bolt]", "3/Cy[]", "4/Di[13:cog,14:pin]"], orders.Select(Shape));
    }

    [Fact]
    public void AnEmptyResultGivesNothing()
    {
        const string sql = "select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct from Orders o left join Lines l on l.OrderId = o.Id where o.Id < 0";

        Assert.Empty(_connection.QueryUnbuffered<Order>(sql));
    }

    [Fact]
    public async Task AnEmptyResultGivesNothingAsynchronously()
    {
        const string sql = "select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct from Orders o left join Lines l on l.OrderId = o.Id where o.Id < 0";

        Assert.Empty(await Collect(_connection.QueryUnbufferedAsync<Order>(sql)));
    }

    [Fact]
    public void OneParentGivesOne()
    {
        Order order = Assert.Single(_connection.QueryUnbuffered<Order>(OrderRows + " where o.Id = 4 order by l.Id"));

        Assert.Equal("4/Di[13:cog,14:pin]", Shape(order));
    }

    // ---- (h) cancellation and abandoning ------------------------------------------------------

    [Fact]
    public async Task CancellingHalfWayStopsTheEnumeration()
    {
        using CancellationTokenSource cancel = new();
        int seen = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (Order order in _connection.QueryUnbufferedAsync<Order>(
                OrderRows + " order by o.Id, l.Id", cancellationToken: cancel.Token))
            {
                seen++;

                if (order.Id == 2)
                {
                    await cancel.CancelAsync();
                }
            }
        });

        Assert.Equal(2, seen);
    }

    private static string TempDatabase() => Path.Combine(Path.GetTempPath(), $"isomerace-stream-{Guid.NewGuid():N}.db");

    private static SqliteConnection FileDatabase(string path)
    {
        using (SqliteConnection setup = new($"Data Source={path};Pooling=False"))
        {
            setup.Execute("""
                create table Orders (Id integer primary key, Customer text);
                create table Lines (Id integer primary key, OrderId integer, Product text);
                insert into Orders values (1, 'Ada'), (2, 'Bo'), (3, 'Cy');
                insert into Lines values (10, 1, 'nut'), (11, 1, 'bolt'), (12, 2, 'gear'), (13, 3, 'cog');
                """);
        }

        return new SqliteConnection($"Data Source={path};Pooling=False");
    }

    [Fact]
    public void AbandoningTheEnumerationClosesWhatTheCallOpened()
    {
        string path = TempDatabase();

        try
        {
            using SqliteConnection connection = FileDatabase(path);
            IEnumerator<Order> orders = connection.QueryUnbuffered<Order>(OrderRows + " order by o.Id, l.Id").GetEnumerator();

            Assert.True(orders.MoveNext());
            Assert.Equal(ConnectionStateOpen, connection.State);

            orders.Dispose();

            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const System.Data.ConnectionState ConnectionStateOpen = System.Data.ConnectionState.Open;

    [Fact]
    public async Task AbandoningTheAsynchronousEnumerationClosesWhatTheCallOpened()
    {
        string path = TempDatabase();

        try
        {
#if !NETFRAMEWORK
            await
#endif
            using SqliteConnection connection = FileDatabase(path);
            IAsyncEnumerator<Order> orders = connection.QueryUnbufferedAsync<Order>(OrderRows + " order by o.Id, l.Id").GetAsyncEnumerator();

            Assert.True(await orders.MoveNextAsync());
            Assert.Equal(ConnectionStateOpen, connection.State);

            await orders.DisposeAsync();

            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AnOpenConnectionStaysOpen()
    {
        using IEnumerator<Order> orders = _connection.QueryUnbuffered<Order>(OrderRows + " order by o.Id, l.Id").GetEnumerator();

        Assert.True(orders.MoveNext());
        orders.Dispose();

        Assert.Equal(System.Data.ConnectionState.Open, _connection.State);
    }

    // ---- (i) shapes that do not fold ----------------------------------------------------------

    [Fact]
    public void AShapeThatDoesNotFoldGivesOneObjectPerRow()
    {
        // Order has a collection, but these columns hold no line.
        List<Order> orders = [.. _connection.QueryUnbuffered<Order>("select Id, Customer from Orders order by Id")];

        Assert.Equal(["1/Ada[]", "2/Bo[]", "3/Cy[]", "4/Di[]"], orders.Select(Shape));

        List<Line> lines = [.. _connection.QueryUnbuffered<Line>("select Id, Product from Lines order by Id")];

        Assert.Equal([10, 11, 12, 13, 14], lines.Select(line => line.Id));
        Assert.Equal(["a", "a", "b"], _connection.QueryUnbuffered<string>("select 'a' union all select 'a' union all select 'b'"));
    }

    [Fact]
    public async Task AShapeThatDoesNotFoldGivesOneObjectPerRowAsynchronously()
    {
        List<Order> orders = await Collect(_connection.QueryUnbufferedAsync<Order>("select Id, Customer from Orders order by Id"));

        Assert.Equal(4, orders.Count);
    }

    // ---- (j) CSV ------------------------------------------------------------------------------

    private const string JoinFile = "Id,Customer,LinesId,LinesProduct\n3,Cy,,\n1,Ada,10,nut\n1,Ada,11,bolt\n2,Bo,12,gear\n";

    [Fact]
    public void ACsvFileThatIsAJoinIsFolded()
    {
        List<Order> orders = [.. Mapper<Order>.Stream(Csv.From(Text(JoinFile)))];

        Assert.Equal(["3/Cy[]", "1/Ada[10:nut,11:bolt]", "2/Bo[12:gear]"], orders.Select(Shape));
    }

    [Fact]
    public async Task ACsvFileThatIsAJoinIsFoldedAsynchronously()
    {
        List<Order> orders = await Collect(Mapper<Order>.StreamAsync(Csv.From(Text(JoinFile))));

        Assert.Equal(["3/Cy[]", "1/Ada[10:nut,11:bolt]", "2/Bo[12:gear]"], orders.Select(Shape));
    }

    [Fact]
    public void ACsvFileWhoseParentsComeApartIsRefused()
    {
        const string file = "Id,Customer,LinesId,LinesProduct\n1,Ada,10,nut\n2,Bo,12,gear\n1,Ada,11,bolt\n";
        List<Order> got = [];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (Order order in Mapper<Order>.Stream(Csv.From(Text(file))))
            {
                got.Add(order);
            }
        });

        Assert.Equal([1, 2], got.Select(order => order.Id));
        Assert.Contains("Order 1", error.Message);
    }

    [Fact]
    public async Task ACsvFileWhoseParentsComeApartIsRefusedAsynchronously()
    {
        const string file = "Id,Customer,LinesId,LinesProduct\n1,Ada,10,nut\n2,Bo,12,gear\n1,Ada,11,bolt\n";

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Collect(Mapper<Order>.StreamAsync(Csv.From(Text(file)))));
    }

    [Fact]
    public void ACsvFileWithOnlyAHeaderGivesNothing()
    {
        Assert.Empty(Mapper<Order>.Stream(Csv.From(Text("Id,Customer,LinesId,LinesProduct\n"))));
        Assert.Empty(Mapper<Order>.Stream(Csv.From(Text(string.Empty))));
    }

    [Fact]
    public async Task ACsvFileWithOnlyAHeaderGivesNothingAsynchronously()
    {
        Assert.Empty(await Collect(Mapper<Order>.StreamAsync(Csv.From(Text("Id,Customer,LinesId,LinesProduct\n")))));
        Assert.Empty(await Collect(Mapper<Order>.StreamAsync(Csv.From(Text(string.Empty)))));
    }

    [Fact]
    public void ACsvFileWhoseColumnsDoNotFoldGivesOneObjectPerRow()
    {
        List<Order> orders = [.. Mapper<Order>.Stream(Csv.From(Text("Id,Customer\n1,Ada\n1,Ada\n2,Bo\n")))];

        Assert.Equal([1, 1, 2], orders.Select(order => order.Id));
    }

    // ---- (k) composite, text and nullable keys ------------------------------------------------

    [Fact]
    public void AKeyOfSeveralPartsStreamsAndNamesAllItsParts()
    {
        const string file = "Row,Col,MarksId,MarksLabel\n1,1,1,a\n1,1,2,b\n2,1,3,c\n1,2,4,d\n";

        List<Grid> grids = [.. Mapper<Grid>.Stream(Csv.From(Text(file)))];

        Assert.Equal(["1,1:1,2", "2,1:3", "1,2:4"], grids.Select(grid => $"{grid.Row},{grid.Col}:{string.Join(",", grid.Marks.Select(mark => mark.Id))}"));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Grid>.Stream(Csv.From(Text(file + "1,1,5,e\n"))).ToList());

        Assert.Contains("Grid (1, 1)", error.Message);
    }

    [Fact]
    public void TextKeysStream()
    {
        const string file = "Name,MarksId,MarksLabel\nb,1,x\nb,2,y\na,3,z\nc,,\n";

        List<Named> named = [.. Mapper<Named>.Stream(Csv.From(Text(file)))];

        Assert.Equal(["b:1,2", "a:3", "c:"], named.Select(item => $"{item.Name}:{string.Join(",", item.Marks.Select(mark => mark.Id))}"));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Named>.Stream(Csv.From(Text(file + "b,9,w\n"))).ToList());

        Assert.Contains("Named b", error.Message);
    }

    [Fact]
    public void NullableKeysStreamAndANullKeyHoldsNoObject()
    {
        const string file = "Id,MarksId,MarksLabel\n5,1,x\n,2,y\n5,3,z\n7,4,w\n,5,v\n";

        List<Optional> optional = [.. Mapper<Optional>.Stream(Csv.From(Text(file)))];

        Assert.Equal(["5:1,3", "7:4"], optional.Select(item => $"{item.Id}:{string.Join(",", item.Marks.Select(mark => mark.Id))}"));

        Assert.Throws<InvalidOperationException>(() => Mapper<Optional>.Stream(Csv.From(Text(file + "5,6,u\n"))).ToList());
    }
}
