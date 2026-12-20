using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace IsomerAce.UnitTests;

public sealed partial class FoldStreamTests
{
    // ---- more models ------------------------------------------------------------------------

    private sealed class Owner
    {
        [Key]
        public string? Name { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Crate
    {
        public Guid Id { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Tower
    {
        public int Id { get; set; }

        public List<Floor> Floors { get; set; } = [];
    }

    private sealed class Floor
    {
        public int Id { get; set; }

        public List<Room> Rooms { get; set; } = [];
    }

    private sealed class Room
    {
        public int Id { get; set; }

        public List<Bed> Beds { get; set; } = [];
    }

    private sealed class Bed
    {
        public int Id { get; set; }

        public string? Label { get; set; }
    }

    // ---- helpers ----------------------------------------------------------------------------

    private static readonly string[] OrderHeader = ["Id", "Customer", "LinesId", "LinesProduct"];

    private static string?[] R(params string?[] cells) => cells;

    /// <summary>A select of literal rows: numbers as numbers, anything else as text, null as null.</summary>
    private static string Sql(string[] header, params string?[][] rows)
    {
        static string Cell(string? cell) => cell is null ? "null" : cell == "BAD" ? "99999999999" : int.TryParse(cell, out _) ? cell : $"'{cell}'";

        return string.Join(
            " union all ",
            rows.Select((row, i) => "select " + string.Join(", ", row.Select((cell, j) => i == 0 ? $"{Cell(cell)} as {header[j]}" : Cell(cell)))));
    }

    private static string CsvText(string[] header, params string?[][] rows)
        => string.Join(",", header) + "\n" + string.Concat(rows.Select(row => string.Join(",", row.Select(cell => cell ?? string.Empty)) + "\n"));

    private sealed record Outcome(string Source, List<string> Got, Exception? Error);

    private static Outcome Drain<T>(string source, IEnumerable<T> items, Func<T, string> shape)
    {
        List<string> got = [];

        try
        {
            foreach (T item in items)
            {
                got.Add(shape(item));
            }
        }
        catch (Exception error)
        {
            return new Outcome(source, got, error);
        }

        return new Outcome(source, got, null);
    }

    private static async Task<Outcome> DrainAsync<T>(string source, IAsyncEnumerable<T> items, Func<T, string> shape)
    {
        List<string> got = [];

        try
        {
            await foreach (T item in items)
            {
                got.Add(shape(item));
            }
        }
        catch (Exception error)
        {
            return new Outcome(source, got, error);
        }

        return new Outcome(source, got, null);
    }

    /// <summary>The same rows through the four unbuffered routes: query, async query, CSV, async CSV.</summary>
    private async Task<List<Outcome>> RunAll<T>(string[] header, string?[][] rows, Func<T, string> shape)
    {
        string sql = Sql(header, rows);
        string csv = CsvText(header, rows);

        return
        [
            Drain("query", _connection.QueryUnbuffered<T>(sql), shape),
            await DrainAsync("async query", _connection.QueryUnbufferedAsync<T>(sql), shape),
            Drain("csv", Mapper<T>.Stream(Csv.From(Text(csv))), shape),
            await DrainAsync("async csv", Mapper<T>.StreamAsync(Csv.From(Text(csv))), shape),
        ];
    }

    private static string Together(string name, string key, bool vowel = false)
        => $"The rows of {name} {key} do not come together: {(vowel ? "an" : "a")} {name} is handed out when its rows end, and this one had been handed out. "
            + $"Order the rows so that those of each {name} follow one another, or read them all before folding.";

    private static bool Same(string[] expected, List<string> got) => expected.SequenceEqual(got);

    private static string Shape(Mark mark) => $"{mark.Id}:{mark.Label}";

    private static string TempDatabaseFile() => Path.Combine(Path.GetTempPath(), $"isomerace-stream-{Guid.NewGuid():N}.db");

    private static void WithFile(Action<SqliteConnection> body)
    {
        string path = TempDatabaseFile();

        try
        {
            using SqliteConnection connection = new($"Data Source={path};Pooling=False");
            body(connection);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task WithFileAsync(Func<SqliteConnection, Task> body)
    {
        string path = TempDatabaseFile();

        try
        {
#if !NETFRAMEWORK
            await
#endif
            using SqliteConnection connection = new($"Data Source={path};Pooling=False");
            await body(connection);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- 1. laziness on the query path ------------------------------------------------------

    private const string OrdersInOrder = OrderRows + " order by o.Id, l.Id";

    // Rows: order 1 has two, orders 2 and 3 one each (3 has no line), order 4 two: seven reads with the one that ends.

    [Fact]
    public void AQueryHandsOutEachParentWhenTheNextParentsFirstRowIsRead()
    {
        ReadLog log = new();
        CountingConnection counting = new(_connection, log);

        using IEnumerator<Order> orders = counting.QueryUnbuffered<Order>(OrdersInOrder).GetEnumerator();

        Assert.Equal(0, log.Reads);

        Assert.True(orders.MoveNext());
        Assert.Equal(1, orders.Current.Id);
        Assert.Equal(2 + 1, log.Reads);
        Assert.False(log.Ended);

        Assert.True(orders.MoveNext());
        Assert.Equal(2, orders.Current.Id);
        Assert.Equal(3 + 1, log.Reads);

        Assert.True(orders.MoveNext());
        Assert.Equal(3, orders.Current.Id);
        Assert.Equal(4 + 1, log.Reads);
        Assert.False(log.Ended);

        Assert.True(orders.MoveNext());
        Assert.Equal(4, orders.Current.Id);
        Assert.True(log.Ended);
        Assert.Equal(6 + 1, log.Reads);

        Assert.False(orders.MoveNext());
        Assert.Equal(6 + 1, log.Reads);
        Assert.Equal(0, log.AsyncReads);
    }

    [Fact]
    public async Task AnAsynchronousQueryHandsOutEachParentWhenTheNextParentsFirstRowIsRead()
    {
        ReadLog log = new();
        CountingConnection counting = new(_connection, log);

        await using IAsyncEnumerator<Order> orders = counting.QueryUnbufferedAsync<Order>(OrdersInOrder).GetAsyncEnumerator();

        Assert.Equal(0, log.Reads);

        Assert.True(await orders.MoveNextAsync());
        Assert.Equal(1, orders.Current.Id);
        Assert.Equal(2 + 1, log.Reads);
        Assert.False(log.Ended);

        Assert.True(await orders.MoveNextAsync());
        Assert.Equal(3 + 1, log.Reads);

        Assert.True(await orders.MoveNextAsync());
        Assert.Equal(4 + 1, log.Reads);
        Assert.False(log.Ended);

        Assert.True(await orders.MoveNextAsync());
        Assert.Equal(4, orders.Current.Id);
        Assert.True(log.Ended);
        Assert.Equal(6 + 1, log.Reads);
        Assert.Equal(log.Reads, log.AsyncReads);

        Assert.False(await orders.MoveNextAsync());
    }

    [Fact]
    public void ACountingConnectionGivesWhatTheConnectionGives()
    {
        ReadLog log = new();
        CountingConnection counting = new(_connection, log);

        Assert.Equal(
            [.. _connection.Query<Order>(OrdersInOrder).Select(Shape)],
            [.. counting.QueryUnbuffered<Order>(OrdersInOrder).Select(Shape)]);
        Assert.Equal(1, log.Readers);
        Assert.Equal(1, log.ReadersDisposed);
    }

    // ---- 2. rows that come apart ------------------------------------------------------------

    [Fact]
    public async Task AKeyThatReturnsAfterTwoOthersIsNamedAndTheParentsBeforeItAreHandedOut()
    {
        string?[][] rows = [R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("3", "c", "30", "r"), R("1", "a", "11", "s")];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.True(Same(["1/a[10:p]", "2/b[20:q]", "3/c[30:r]"], outcome.Got), outcome.Source);
            Assert.Equal(Together("Order", "1", vowel: true), outcome.Error?.Message);
            Assert.IsType<InvalidOperationException>(outcome.Error);
        }
    }

    [Fact]
    public async Task ARowThatReturnsAsTheLastRowStillHandsOutTheParentsBeforeItAndThenFails()
    {
        string?[][] rows = [R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("2", "b", "21", "r"), R("1", "a", "11", "s")];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.True(Same(["1/a[10:p]", "2/b[20:q,21:r]"], outcome.Got), outcome.Source);
            Assert.IsType<InvalidOperationException>(outcome.Error);
            Assert.Contains("Order 1", outcome.Error!.Message);
        }
    }

    [Fact]
    public async Task NothingIsHandedOutAfterTheErrorEvenWhenValidRowsFollow()
    {
        string?[][] rows =
        [
            R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("1", "a", "11", "s"), R("3", "c", "30", "r"), R("4", "d", "40", "t"), R("4", "d", "41", "u"),
        ];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.True(Same(["1/a[10:p]", "2/b[20:q]"], outcome.Got), outcome.Source);
            Assert.IsType<InvalidOperationException>(outcome.Error);
        }
    }

    [Fact]
    public void TheErrorComesAtTheOffendingRowAndNotLater()
    {
        // Rows: one parent per row, and then the key of the first parent again, followed by many valid rows.
        for (int offending = 2; offending <= 6; offending++)
        {
            List<string?[]> rows = [];

            for (int i = 0; i < offending; i++)
            {
                rows.Add(R((i + 1).ToString(), "x", (i + 100).ToString(), "p"));
            }

            rows.Add(R("1", "x", "999", "again"));

            for (int i = 0; i < 20; i++)
            {
                rows.Add(R((i + 50).ToString(), "x", (i + 200).ToString(), "p"));
            }

            ReadLog log = new();
            CountingConnection counting = new(_connection, log);
            List<int> got = [];

            Assert.Throws<InvalidOperationException>(() =>
            {
                foreach (Order order in counting.QueryUnbuffered<Order>(Sql(OrderHeader, [.. rows])))
                {
                    got.Add(order.Id);
                }
            });

            Assert.True(log.Reads <= offending + 2, $"offending row {offending}: {log.Reads} rows read");
            Assert.Equal(Enumerable.Range(1, offending), got);
        }
    }

    [Fact]
    public async Task TheAsynchronousErrorComesAtTheOffendingRowAndNotLater()
    {
        for (int offending = 2; offending <= 6; offending++)
        {
            List<string?[]> rows = [];

            for (int i = 0; i < offending; i++)
            {
                rows.Add(R((i + 1).ToString(), "x", (i + 100).ToString(), "p"));
            }

            rows.Add(R("1", "x", "999", "again"));

            for (int i = 0; i < 20; i++)
            {
                rows.Add(R((i + 50).ToString(), "x", (i + 200).ToString(), "p"));
            }

            ReadLog log = new();
            CountingConnection counting = new(_connection, log);
            List<int> got = [];

            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await foreach (Order order in counting.QueryUnbufferedAsync<Order>(Sql(OrderHeader, [.. rows])))
                {
                    got.Add(order.Id);
                }
            });

            Assert.True(log.Reads <= offending + 2, $"offending row {offending}: {log.Reads} rows read");
            Assert.Equal(Enumerable.Range(1, offending), got);
        }
    }

    [Fact]
    public async Task TheMessageNamesAKeyOfTwoPartsAndUsesAForAClassThatStartsWithAConsonant()
    {
        string[] header = ["Row", "Col", "MarksId", "MarksLabel"];
        string?[][] rows = [R("1", "1", "1", "a"), R("2", "1", "2", "b"), R("1", "1", "3", "c")];

        foreach (Outcome outcome in await RunAll<Grid>(header, rows, grid => $"{grid.Row},{grid.Col}"))
        {
            Assert.True(Same(["1,1", "2,1"], outcome.Got), outcome.Source);
            Assert.Equal(Together("Grid", "(1, 1)"), outcome.Error?.Message);
        }

        Assert.StartsWith("The rows of Grid (1, 1) do not come together: a Grid is handed out", Together("Grid", "(1, 1)"));
    }

    [Fact]
    public async Task TheMessageNamesAStringKeyAndUsesAnForAClassThatStartsWithAVowel()
    {
        string[] header = ["Name", "MarksId", "MarksLabel"];
        string?[][] rows = [R("b", "1", "x"), R("a", "2", "y"), R("b", "3", "z")];

        foreach (Outcome outcome in await RunAll<Named>(header, rows, named => named.Name!))
        {
            Assert.True(Same(["b", "a"], outcome.Got), outcome.Source);
            Assert.Equal(Together("Named", "b"), outcome.Error?.Message);
        }

        foreach (Outcome outcome in await RunAll<Owner>(header, rows, owner => owner.Name!))
        {
            Assert.True(Same(["b", "a"], outcome.Got), outcome.Source);
            Assert.Equal(Together("Owner", "b", vowel: true), outcome.Error?.Message);
            Assert.Contains("an Owner is handed out", outcome.Error!.Message);
        }
    }

    // ---- 3. memory with every level ---------------------------------------------------------

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Remember(List<WeakReference> weak, Till till)
    {
        weak.Add(new WeakReference(till));
        weak.Add(new WeakReference(till.Payments[0]));
        weak.Add(new WeakReference(till.Lines[0]));
        weak.Add(new WeakReference(till.Lines[0].Parts[0]));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Remember(List<WeakReference> weak, Tower tower)
    {
        weak.Add(new WeakReference(tower));
        weak.Add(new WeakReference(tower.Floors[0]));
        weak.Add(new WeakReference(tower.Floors[0].Rooms[0]));
        weak.Add(new WeakReference(tower.Floors[0].Rooms[0].Beds[0]));
    }

    [Fact]
    public void AParentWithLinesPartsAndPaymentsHandedOutCanBeCollectedWhileTheStreamRuns()
    {
        StringBuilder text = new("Id,Name,LinesId,LinesProduct,LinesPartsId,LinesPartsLabel,PaymentsId,PaymentsAmount\n");

        for (int i = 1; i <= 3000; i++)
        {
            for (int line = 1; line <= 2; line++)
            {
                for (int part = 1; part <= 2; part++)
                {
                    for (int payment = 1; payment <= 2; payment++)
                    {
                        text.Append($"{i},n{i},{line},p{line},{part},t{part},{payment},{i * 10 + payment}\n");
                    }
                }
            }
        }

        List<WeakReference> weak = [];
        int count = 0;
        bool gone = false;

        foreach (Till till in Mapper<Till>.Stream(Csv.From(Text(text.ToString()))))
        {
            if (count < 100)
            {
                Remember(weak, till);
            }

            count++;

            if (count == 2000)
            {
                gone = AllGone(weak);
            }
        }

        Assert.Equal(3000, count);
        Assert.Equal(400, weak.Count);
        Assert.True(gone, "a payment, line or part of a parent that was handed out is still held by the run");
    }

    [Fact]
    public void AParentThreeCollectionsDeepHandedOutCanBeCollectedWhileTheStreamRuns()
    {
        StringBuilder text = new("Id,FloorsId,FloorsRoomsId,FloorsRoomsBedsId,FloorsRoomsBedsLabel\n");

        for (int i = 1; i <= 3000; i++)
        {
            for (int floor = 1; floor <= 2; floor++)
            {
                for (int room = 1; room <= 2; room++)
                {
                    for (int bed = 1; bed <= 2; bed++)
                    {
                        text.Append($"{i},{floor},{room},{bed},b{bed}\n");
                    }
                }
            }
        }

        List<WeakReference> weak = [];
        int count = 0;
        bool gone = false;

        foreach (Tower tower in Mapper<Tower>.Stream(Csv.From(Text(text.ToString()))))
        {
            if (count < 100)
            {
                Remember(weak, tower);
            }

            count++;

            if (count == 2000)
            {
                gone = AllGone(weak);
            }
        }

        Assert.Equal(3000, count);
        Assert.Equal(400, weak.Count);
        Assert.True(gone, "an object at some depth of a parent that was handed out is still held by the run");
    }

    [Fact]
    public void AQueryAlsoLetsGoOfTheParentsItHandedOut()
    {
        const string sql = """
            with recursive n(i) as (select 1 union all select i + 1 from n where i < 3000)
            select i as Id, 'n' || i as Name, l.v as LinesId, 'p' as LinesProduct, 1 as LinesPartsId, 't' as LinesPartsLabel, 1 as PaymentsId, i as PaymentsAmount
            from n, (select 1 as v union all select 2) l
            order by i, l.v
            """;

        List<WeakReference> weak = [];
        int count = 0;
        bool gone = false;

        foreach (Till till in _connection.QueryUnbuffered<Till>(sql))
        {
            if (count < 100)
            {
                Remember(weak, till);
            }

            count++;

            if (count == 2000)
            {
                gone = AllGone(weak);
            }
        }

        Assert.Equal(3000, count);
        Assert.True(gone, "a part, line or payment of a parent that was handed out is still held by the query");
    }

    // ---- 4. child keys shared between parents -----------------------------------------------

    [Fact]
    public async Task TwoParentsWhoseLinesHaveTheSameIdsEachGetTheirOwnLines()
    {
        string?[][] rows =
        [
            R("1", "a", "10", "nut"), R("1", "a", "11", "bolt"), R("2", "b", "11", "gear"), R("2", "b", "10", "cog"), R("2", "b", "12", "pin"),
        ];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.Null(outcome.Error);
            Assert.True(Same(["1/a[10:nut,11:bolt]", "2/b[11:gear,10:cog,12:pin]"], outcome.Got), outcome.Source);
        }

        List<Order> orders = [.. _connection.QueryUnbuffered<Order>(Sql(OrderHeader, rows))];

        Assert.NotSame(orders[0].Lines[0], orders[1].Lines[1]);
        Assert.NotSame(orders[0].Lines[1], orders[1].Lines[0]);
        Assert.Equal([.. _connection.Query<Order>(Sql(OrderHeader, rows)).Select(Shape)], orders.Select(Shape));
    }

    [Fact]
    public async Task TwoParentsWhoseLinesAndPartsHaveTheSameIdsEachGetTheirOwnLinesAndParts()
    {
        string[] header = ["Id", "Name", "LinesId", "LinesProduct", "LinesPartsId", "LinesPartsLabel"];
        string?[][] rows =
        [
            R("1", "A", "10", "a", "100", "x"), R("1", "A", "10", "a", "101", "y"),
            R("2", "B", "10", "b", "100", "z"), R("2", "B", "10", "b", "101", "w"), R("2", "B", "11", "c", "101", "v"),
        ];

        foreach (Outcome outcome in await RunAll<Deep>(header, rows, Shape))
        {
            Assert.Null(outcome.Error);
            Assert.True(Same(["1/A[10:a<100:x,101:y>]", "2/B[10:b<100:z,101:w>;11:c<101:v>]"], outcome.Got), outcome.Source);
        }

        List<Deep> deeps = [.. _connection.QueryUnbuffered<Deep>(Sql(header, rows))];

        Assert.NotSame(deeps[0].Lines[0], deeps[1].Lines[0]);
        Assert.NotSame(deeps[0].Lines[0].Parts[0], deeps[1].Lines[0].Parts[0]);
        Assert.NotSame(deeps[0].Lines[0].Parts[1], deeps[1].Lines[0].Parts[1]);
    }

    // ---- 5. failing rows --------------------------------------------------------------------

    private static (Type? Type, string? Message) Failure(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            return (error.GetType(), error.Message);
        }

        return (null, null);
    }

    private static async Task<(Type? Type, string? Message)> FailureAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception error)
        {
            return (error.GetType(), error.Message);
        }

        return (null, null);
    }

    [Fact]
    public async Task AnUnconvertibleValueGivesTheSameErrorFromEveryWayOfQuerying()
    {
        string folded = Sql(OrderHeader, R("1", "Ada", "BAD", "nut"));
        string flat = Sql(["Id", "Product"], R("BAD", "nut"));

        var buffered = Failure(() => _connection.Query<Order>(folded));
        Assert.NotNull(buffered.Type);

        Assert.Equal(buffered, Failure(() => _connection.QueryUnbuffered<Order>(folded).ToList()));
        Assert.Equal(buffered, await FailureAsync(() => Collect(_connection.QueryUnbufferedAsync<Order>(folded))));

        var bufferedFlat = Failure(() => _connection.Query<Line>(flat));
        Assert.NotNull(bufferedFlat.Type);

        Assert.Equal(bufferedFlat, Failure(() => _connection.QueryUnbuffered<Line>(flat).ToList()));
        Assert.Equal(bufferedFlat, await FailureAsync(() => Collect(_connection.QueryUnbufferedAsync<Line>(flat))));
    }

    [Fact]
    public async Task AnUnconvertibleValueGivesTheSameErrorFromEveryWayOfReadingCsv()
    {
        string folded = CsvText(OrderHeader, R("1", "Ada", "BAD", "nut"));
        string flat = CsvText(["Id", "Product"], R("BAD", "nut"));

        var mapped = Failure(() =>
        {
            using CsvReader reader = Csv.From(Text(folded)).Open();
            Mapper<Order>.MapAll(reader);
        });

        Assert.NotNull(mapped.Type);
        Assert.Equal(mapped, Failure(() => Mapper<Order>.Stream(Csv.From(Text(folded))).ToList()));
        Assert.Equal(mapped, await FailureAsync(() => Collect(Mapper<Order>.StreamAsync(Csv.From(Text(folded))))));

        var mappedFlat = Failure(() =>
        {
            using CsvReader reader = Csv.From(Text(flat)).Open();
            Mapper<Line>.MapAll(reader);
        });

        Assert.NotNull(mappedFlat.Type);
        Assert.Equal(mappedFlat, Failure(() => Mapper<Line>.Stream(Csv.From(Text(flat))).ToList()));
        Assert.Equal(mappedFlat, await FailureAsync(() => Collect(Mapper<Line>.StreamAsync(Csv.From(Text(flat))))));
    }

    [Fact]
    public async Task ABadFirstRowOfTheNextParentHandsOutTheParentBeforeItAndThenFails()
    {
        string?[][] rows = [R("1", "Ada", "10", "nut"), R("2", "Bo", "BAD", "gear")];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.True(Same(["1/Ada[10:nut]"], outcome.Got), outcome.Source);
            Assert.NotNull(outcome.Error);
        }
    }

    [Fact]
    public async Task ABadFirstRowOfTheNextParentWithMoreRowsAfterItStopsAtOnce()
    {
        string?[][] rows = [R("1", "Ada", "10", "nut"), R("2", "Bo", "BAD", "gear"), R("2", "Bo", "12", "cog"), R("3", "Cy", "13", "pin")];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.True(Same(["1/Ada[10:nut]"], outcome.Got), outcome.Source);
            Assert.NotNull(outcome.Error);
        }
    }

    [Fact]
    public async Task ABadLaterRowOfAParentHandsOutTheParentsBeforeAndNotTheBrokenOne()
    {
        string?[][] rows = [R("1", "Ada", "10", "nut"), R("2", "Bo", "12", "gear"), R("2", "Bo", "BAD", "cog"), R("3", "Cy", "13", "pin")];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.True(Same(["1/Ada[10:nut]"], outcome.Got), outcome.Source);
            Assert.NotNull(outcome.Error);
        }
    }

    [Fact]
    public async Task ABadLaterRowOfTheFirstParentHandsOutNothing()
    {
        string?[][] rows = [R("1", "Ada", "10", "nut"), R("1", "Ada", "BAD", "bolt"), R("2", "Bo", "12", "gear")];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.Empty(outcome.Got);
            Assert.NotNull(outcome.Error);
        }
    }

    [Fact]
    public async Task ABadRowThatIsAlsoAReturningKeyFailsAndHandsOutNothingWrong()
    {
        string?[][] rows = [R("1", "Ada", "10", "nut"), R("2", "Bo", "12", "gear"), R("1", "Ada", "BAD", "bolt")];
        string[] allowed = ["1/Ada[10:nut]", "2/Bo[12:gear]"];

        foreach (Outcome outcome in await RunAll<Order>(OrderHeader, rows, Shape))
        {
            Assert.NotNull(outcome.Error);
            Assert.True(outcome.Got.SequenceEqual(allowed.Take(outcome.Got.Count)), $"{outcome.Source}: {string.Join("|", outcome.Got)}");
        }
    }

    // ---- 6. clean-up ------------------------------------------------------------------------

    private static readonly string ComesApart = Sql(
        OrderHeader, R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("1", "a", "11", "s"), R("3", "c", "30", "r"));

    private static readonly string BadRow = Sql(
        OrderHeader, R("1", "a", "10", "p"), R("2", "b", "BAD", "q"), R("3", "c", "30", "r"));

    [Fact]
    public void AConnectionTheCallOpenedIsClosedAfterRowsComeApart()
    {
        WithFile(connection =>
        {
            Assert.Throws<InvalidOperationException>(() => connection.QueryUnbuffered<Order>(ComesApart).ToList());
            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        });
    }

    [Fact]
    public void AConnectionTheCallOpenedIsClosedAfterABadRow()
    {
        WithFile(connection =>
        {
            Assert.ThrowsAny<Exception>(() => connection.QueryUnbuffered<Order>(BadRow).ToList());
            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        });
    }

    [Fact]
    public async Task AConnectionTheCallOpenedIsClosedAfterAsynchronousRowsComeApartOrAreBad()
    {
        await WithFileAsync(async connection =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Collect(connection.QueryUnbufferedAsync<Order>(ComesApart)));
            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);

            await Assert.ThrowsAnyAsync<Exception>(() => Collect(connection.QueryUnbufferedAsync<Order>(BadRow)));
            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        });
    }

    [Fact]
    public void AConnectionTheCallOpenedIsClosedAfterTheConsumerStopsHalfWay()
    {
        WithFile(connection =>
        {
            foreach (Order order in connection.QueryUnbuffered<Order>(Sql(OrderHeader, R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("3", "c", "30", "r"))))
            {
                Assert.Equal(System.Data.ConnectionState.Open, connection.State);

                if (order.Id == 2)
                {
                    break;
                }
            }

            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);

            Assert.Throws<NotSupportedException>(() =>
            {
                foreach (Order order in connection.QueryUnbuffered<Order>(Sql(OrderHeader, R("1", "a", "10", "p"), R("2", "b", "20", "q"))))
                {
                    throw new NotSupportedException();
                }
            });

            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        });
    }

    [Fact]
    public async Task AConnectionTheCallOpenedIsClosedAfterCancellationHalfWay()
    {
        await WithFileAsync(async connection =>
        {
            using CancellationTokenSource cancel = new();
            int seen = 0;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (Order order in connection.QueryUnbufferedAsync<Order>(
                    Sql(OrderHeader, R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("3", "c", "30", "r"), R("4", "d", "40", "s")),
                    cancellationToken: cancel.Token))
                {
                    seen++;

                    if (order.Id == 2)
                    {
                        await cancel.CancelAsync();
                    }
                }
            });

            Assert.Equal(2, seen);
            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        });
    }

    [Fact]
    public async Task AConnectionTheCallOpenedIsClosedAfterTheAsynchronousConsumerStopsHalfWay()
    {
        await WithFileAsync(async connection =>
        {
            await foreach (Order order in connection.QueryUnbufferedAsync<Order>(
                Sql(OrderHeader, R("1", "a", "10", "p"), R("2", "b", "20", "q"), R("3", "c", "30", "r"))))
            {
                if (order.Id == 2)
                {
                    break;
                }
            }

            Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        });
    }

    [Fact]
    public void AfterAbandoningHalfWayAnotherCommandRunsOnTheCallersConnection()
    {
        ReadLog log = new();
        CountingConnection counting = new(_connection, log);

        IEnumerator<Order> orders = counting.QueryUnbuffered<Order>(OrdersInOrder).GetEnumerator();

        Assert.True(orders.MoveNext());
        Assert.Equal(1, log.Readers);
        Assert.Equal(0, log.ReadersDisposed);

        orders.Dispose();

        Assert.Equal(1, log.ReadersDisposed);
        Assert.Equal(System.Data.ConnectionState.Open, counting.State);
        Assert.Equal(4, counting.ExecuteScalar<int>("select count(*) from Orders"));
    }

    [Fact]
    public async Task AfterAbandoningHalfWayTheAsynchronousFormReleasesTheReaderToo()
    {
        ReadLog log = new();
        CountingConnection counting = new(_connection, log);

        IAsyncEnumerator<Order> orders = counting.QueryUnbufferedAsync<Order>(OrdersInOrder).GetAsyncEnumerator();

        Assert.True(await orders.MoveNextAsync());
        Assert.Equal(0, log.ReadersDisposed);

        await orders.DisposeAsync();

        Assert.Equal(1, log.ReadersDisposed);
        Assert.Equal(4, await counting.ExecuteScalarAsync<int>("select count(*) from Orders"));
    }

    [Fact]
    public void AfterRowsComeApartTheReaderIsReleasedToo()
    {
        ReadLog log = new();
        CountingConnection counting = new(_connection, log);

        Assert.Throws<InvalidOperationException>(() => counting.QueryUnbuffered<Order>(ComesApart).ToList());

        Assert.Equal(1, log.ReadersDisposed);
        Assert.Equal(1, counting.ExecuteScalar<int>("select 1"));
    }

    private const string ComesApartFile = "Id,Customer,LinesId,LinesProduct\n1,a,10,p\n2,b,20,q\n1,a,11,s\n3,c,30,r\n";

    private static DisposeProbe Probe(string text) => new(new UTF8Encoding(false).GetBytes(text));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamIsDisposedAfterAnErrorUnlessItWasToBeLeftOpen(bool leaveOpen)
    {
        DisposeProbe stream = Probe(ComesApartFile);

        Assert.Throws<InvalidOperationException>(() => Mapper<Order>.Stream(Csv.From(stream, leaveOpen: leaveOpen)).ToList());

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAsynchronousCsvStreamIsDisposedAfterAnErrorUnlessItWasToBeLeftOpen(bool leaveOpen)
    {
        DisposeProbe stream = Probe(ComesApartFile);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Collect(Mapper<Order>.StreamAsync(Csv.From(stream, leaveOpen: leaveOpen))));

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamIsDisposedAfterABadValueUnlessItWasToBeLeftOpen(bool leaveOpen)
    {
        DisposeProbe stream = Probe("Id,Customer,LinesId,LinesProduct\n1,a,10,p\n2,b,BAD,q\n");

        Assert.ThrowsAny<Exception>(() => Mapper<Order>.Stream(Csv.From(stream, leaveOpen: leaveOpen)).ToList());

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamIsDisposedAfterAbandoningUnlessItWasToBeLeftOpen(bool leaveOpen)
    {
        DisposeProbe stream = Probe(ComesApartFile);

        using (IEnumerator<Order> orders = Mapper<Order>.Stream(Csv.From(stream, leaveOpen: leaveOpen)).GetEnumerator())
        {
            Assert.True(orders.MoveNext());
            Assert.False(stream.Disposed);
        }

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAsynchronousCsvStreamIsDisposedAfterAbandoningUnlessItWasToBeLeftOpen(bool leaveOpen)
    {
        DisposeProbe stream = Probe(ComesApartFile);

        await using (IAsyncEnumerator<Order> orders = Mapper<Order>.StreamAsync(Csv.From(stream, leaveOpen: leaveOpen)).GetAsyncEnumerator())
        {
            Assert.True(await orders.MoveNextAsync());
            Assert.False(stream.Disposed);
        }

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAsynchronousCsvStreamIsDisposedAfterACancellationUnlessItWasToBeLeftOpen(bool leaveOpen)
    {
        DisposeProbe stream = Probe(ComesApartFile);
        using CancellationTokenSource cancel = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (Order order in Mapper<Order>.StreamAsync(Csv.From(stream, leaveOpen: leaveOpen), cancel.Token))
            {
                await cancel.CancelAsync();
            }
        });

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    // ---- 7. keys ----------------------------------------------------------------------------

    [Fact]
    public async Task TextKeysThatDifferOnlyInCaseAreTwoParents()
    {
        string[] header = ["Name", "MarksId", "MarksLabel"];
        string?[][] rows = [R("a", "1", "x"), R("a", "2", "y"), R("A", "3", "z"), R("A", "4", "w")];
        Func<Named, string> shape = named => $"{named.Name}:{string.Join(",", named.Marks.Select(Shape))}";

        string[] expected = ["a:1:x,2:y", "A:3:z,4:w"];

        Assert.Equal(expected, _connection.Query<Named>(Sql(header, rows)).Select(shape));

        foreach (Outcome outcome in await RunAll(header, rows, shape))
        {
            Assert.Null(outcome.Error);
            Assert.True(expected.SequenceEqual(outcome.Got), outcome.Source);
        }
    }

    [Fact]
    public async Task AGuidKeyStreamsAsItIsBuffered()
    {
        string a = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
        string b = "11111111-2222-3333-4444-555555555555";
        string c = "c0ffee00-0000-4000-8000-000000000001";
        string[] header = ["Id", "MarksId", "MarksLabel"];
        string?[][] rows = [R(b, "1", "x"), R(b, "2", "y"), R(a, "3", "z"), R(c, "4", "w"), R(c, "5", "v")];
        Func<Crate, string> shape = crate => $"{crate.Id}:{string.Join(",", crate.Marks.Select(Shape))}";

        List<string> buffered = [.. _connection.Query<Crate>(Sql(header, rows)).Select(shape)];

        Assert.Equal([$"{b}:1:x,2:y", $"{a}:3:z", $"{c}:4:w,5:v"], buffered);

        foreach (Outcome outcome in await RunAll(header, rows, shape))
        {
            Assert.Null(outcome.Error);
            Assert.True(buffered.SequenceEqual(outcome.Got), outcome.Source);
        }
    }

    [Fact]
    public void ARowWithoutAKeyBetweenRowsOfOneParentDoesNotSplitIt()
    {
        string sql = Sql(OrderHeader, R("1", "x", "10", "a"), R(null, "y", "99", "z"), R("1", "x", "11", "b"), R("2", "w", "12", "c"));

        Assert.Equal(["1/x[10:a,11:b]", "2/w[12:c]"], _connection.Query<Order>(sql).Select(Shape));
        Assert.Equal(["1/x[10:a,11:b]", "2/w[12:c]"], _connection.QueryUnbuffered<Order>(sql).Select(Shape));
    }

    [Fact]
    public async Task ARowWithoutAKeyBetweenRowsOfOneParentDoesNotSplitItAsynchronously()
    {
        string sql = Sql(OrderHeader, R("1", "x", "10", "a"), R(null, "y", "99", "z"), R("1", "x", "11", "b"), R("2", "w", "12", "c"));

        Assert.Equal(["1/x[10:a,11:b]", "2/w[12:c]"], (await Collect(_connection.QueryUnbufferedAsync<Order>(sql))).Select(Shape));
    }

    [Fact]
    public void OneVeryLargeParentStreamsAsItIsBuffered()
    {
        _connection.Execute("""
            create table Big (Id integer, Name text, LinesId integer, LinesProduct text, LinesPartsId integer, LinesPartsLabel text,
                PaymentsId integer, PaymentsAmount integer);
            with recursive n(i) as (select 1 union all select i + 1 from n where i < 100000)
            insert into Big
            select 1, 'big', i, 'p' || i, null, null, y.v, y.v * 2
            from n, (select 1 as v union all select 2 union all select 3) y;
            """);

        const string sql = "select * from Big order by LinesId, PaymentsId";

        Till buffered = Assert.Single(_connection.Query<Till>(sql));
        Till streamed = Assert.Single(_connection.QueryUnbuffered<Till>(sql));

        Assert.Equal(100_000, streamed.Lines.Count);
        Assert.Equal(3, streamed.Payments.Count);
        Assert.Equal(Shape(buffered), Shape(streamed));
        Assert.Equal("100000:p100000<>", Shape(streamed.Lines[^1]));
    }

    [Fact]
    public void AnUnbufferedQueryEnumeratedTwiceGivesTheSameResultBothTimes()
    {
        IEnumerable<Till> query = _connection.QueryUnbuffered<Till>(TillRows + " order by o.Id, l.Id, p.Id, y.Id");

        List<Till> first = [.. query];
        List<Till> second = [.. query];

        Assert.Equal(4, first.Count);
        Assert.Equal(first.Select(Shape), second.Select(Shape));
        Assert.NotSame(first[0], second[0]);
        Assert.NotSame(first[0].Lines[0], second[0].Lines[0]);
        Assert.Equal([.. _connection.Query<Till>(TillRows + " order by o.Id, l.Id, p.Id, y.Id").Select(Shape)], first.Select(Shape));
    }

    [Fact]
    public void AnUnbufferedQueryEnumeratedTwiceWithAnErrorFailsBothTimes()
    {
        IEnumerable<Order> query = _connection.QueryUnbuffered<Order>(Apart);

        for (int run = 0; run < 2; run++)
        {
            List<int> got = [];

            Assert.Throws<InvalidOperationException>(() =>
            {
                foreach (Order order in query)
                {
                    got.Add(order.Id);
                }
            });

            Assert.Equal([1, 2], got);
        }
    }
}
