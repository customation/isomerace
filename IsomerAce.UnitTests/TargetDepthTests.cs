using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// How deep a write goes: 1,000 objects, collections and dictionaries inside one another are written, and the
/// next level fails and says so, on every runtime and whatever the size of the stack. Each item that is written
/// starts at the outermost level. A target that is given a limit of its own when it is made writes that many
/// levels, in every method it compiles.
/// </summary>
public sealed partial class TargetDepthTests
{
    private const int Limit = 1000;

    private const string TooDeep = "The objects are nested too deep to write. A graph with a cycle cannot be written.";

    /// <summary>A target whose writer has no limit of its own on how deep it goes: every level it opens leaves a mark.</summary>
    private sealed class Marking : Target<StringBuilder, string>
    {
        public Marking(int maxDepth = 1_000)
            : base(name => name, maxDepth: maxDepth)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
            PutElement<int>((writer, value) => writer.Append(value).Append(';'));
            Item(writer => writer.Append('{'), writer => writer.Append('}'));
            Nested((writer, name) => writer.Append(name).Append(":{"), writer => writer.Append('}'));
            Collection((writer, name) => writer.Append(name).Append(":["), writer => writer.Append(']'));
            Items(writer => writer.Append('['), writer => writer.Append(']'));
        }
    }

    private static readonly Marking Target = new();

    private sealed class Link
    {
        public int Id { get; set; }

        public Link? Next { get; set; }
    }

    private sealed class Box
    {
        public object? Value { get; set; }
    }

    private class Shape
    {
        public Shape? Inner { get; set; }
    }

    private sealed class Circle : Shape
    {
        public int Radius { get; set; }
    }

    private sealed class Branch
    {
        public List<Branch>? Twigs { get; set; }
    }

    private sealed class Shelf
    {
        public Dictionary<string, Shelf>? Rows { get; set; }
    }

    private sealed class Part
    {
        public object? Inner { get; set; }
    }

    private sealed class Batch
    {
        public List<DataRow>? Rows { get; set; }
    }

    /// <summary>
    /// An item of a source that is not registered. It holds one of its own type, which the same source reads,
    /// and items of its source in a list, each of which is written through the source it carries.
    /// </summary>
    private sealed class Knot
    {
        public int Id { get; set; }

        public Knot? Inner { get; set; }

        public List<SourceItem<Knot>>? Kids { get; set; }
    }

    private sealed class KnotSource : Source<Knot>
    {
        protected override IReadOnlyList<string>? Names => ["Id", "Inner", "Kids"];

        protected override SourceValue<Knot>? Find(IReadOnlyList<string> names)
            => names[0] switch
            {
                "Id" => Of(static knot => knot.Id, "Id"),
                "Inner" => Of(static knot => knot.Inner, "Inner"),
                _ => Of(static knot => knot.Kids, "Kids"),
            };
    }

    /// <summary>A single value to <see cref="Relaying"/>, whose put writes what it holds with a write of its own.</summary>
    private sealed class Parcel(Link content)
    {
        public Link Content => content;
    }

    private sealed class Crate
    {
        public Crate? Next { get; set; }

        public Parcel? Parcel { get; set; }
    }

    /// <summary>A target with a put that starts a write: the parcel's content goes to the same writer through <see cref="Marking"/>.</summary>
    private sealed class Relaying : Target<StringBuilder, string>
    {
        public Relaying()
            : base(name => name)
        {
            Put<Parcel>((writer, name, value) => Mapper.Write(value.Content, Target.To(writer.Append(name).Append('>'))));
            Item(writer => writer.Append('{'), writer => writer.Append('}'));
            Nested((writer, name) => writer.Append(name).Append(":{"), writer => writer.Append('}'));
        }
    }

    /// <summary>
    /// Fifteen values. With one more an object has as many as its method may read and still look at the stack
    /// at every 16th level only.
    /// </summary>
    private abstract class Fifteen
    {
        public int V01 { get; set; }

        public int V02 { get; set; }

        public int V03 { get; set; }

        public int V04 { get; set; }

        public int V05 { get; set; }

        public int V06 { get; set; }

        public int V07 { get; set; }

        public int V08 { get; set; }

        public int V09 { get; set; }

        public int V10 { get; set; }

        public int V11 { get; set; }

        public int V12 { get; set; }

        public int V13 { get; set; }

        public int V14 { get; set; }

        public int V15 { get; set; }
    }

    /// <summary>An object of 16 values, the next of its class among them.</summary>
    private sealed class Sixteen : Fifteen
    {
        public Sixteen? Next { get; set; }
    }

    /// <summary>An object of 17 values, which is one too many: its method looks at the stack on every level.</summary>
    private sealed class Seventeen : Fifteen
    {
        public int V16 { get; set; }

        public Seventeen? Next { get; set; }
    }

    /// <summary>A reader that is only an <see cref="IDataReader"/>, so its rows are read through the interface.</summary>
    private sealed class PlainReader(DbDataReader inner) : IDataReader
    {
        public object this[int i] => inner[i];

        public object this[string name] => inner[name];

        public int Depth => inner.Depth;

        public bool IsClosed => inner.IsClosed;

        public int RecordsAffected => inner.RecordsAffected;

        public int FieldCount => inner.FieldCount;

        public void Close() => inner.Close();

        public void Dispose() => inner.Dispose();

        public bool GetBoolean(int i) => inner.GetBoolean(i);

        public byte GetByte(int i) => inner.GetByte(i);

        public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length)
            => inner.GetBytes(i, fieldOffset, buffer, bufferoffset, length);

        public char GetChar(int i) => inner.GetChar(i);

        public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length)
            => inner.GetChars(i, fieldoffset, buffer, bufferoffset, length);

        public IDataReader GetData(int i) => throw new NotSupportedException();

        public string GetDataTypeName(int i) => inner.GetDataTypeName(i);

        public DateTime GetDateTime(int i) => inner.GetDateTime(i);

        public decimal GetDecimal(int i) => inner.GetDecimal(i);

        public double GetDouble(int i) => inner.GetDouble(i);

        public Type GetFieldType(int i) => inner.GetFieldType(i);

        public float GetFloat(int i) => inner.GetFloat(i);

        public Guid GetGuid(int i) => inner.GetGuid(i);

        public short GetInt16(int i) => inner.GetInt16(i);

        public int GetInt32(int i) => inner.GetInt32(i);

        public long GetInt64(int i) => inner.GetInt64(i);

        public string GetName(int i) => inner.GetName(i);

        public int GetOrdinal(string name) => inner.GetOrdinal(name);

        public DataTable? GetSchemaTable() => inner.GetSchemaTable();

        public string GetString(int i) => inner.GetString(i);

        public object GetValue(int i) => inner.GetValue(i);

        public int GetValues(object[] values) => inner.GetValues(values);

        public bool IsDBNull(int i) => inner.IsDBNull(i);

        public bool NextResult() => inner.NextResult();

        public bool Read() => inner.Read();
    }

    /// <summary>How many objects, collections and dictionaries the writer was told to open.</summary>
    private static int Opened(StringBuilder writer) => writer.ToString().Count(mark => mark is '{' or '[');

    /// <summary>
    /// Runs <paramref name="action"/> on a thread whose stack holds any graph of these tests many times over, so
    /// that what ends a write is the limit and never the stack.
    /// </summary>
    private static void OnAWideStack(Action action) => OnAThread(16 * 1024 * 1024, action);

    private static void OnAThread(int stackSize, Action action)
    {
        ExceptionDispatchInfo? failure = null;

        Thread thread = new(
            () =>
            {
                try
                {
                    action();
                }
                catch (Exception error)
                {
                    failure = ExceptionDispatchInfo.Capture(error);
                }
            },
            stackSize);

        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    /// <summary>How a write that was too deep ended: after how many opened levels, and whether the stack ended it and not the limit.</summary>
    private readonly record struct End(int Opened, bool ByTheStack);

    /// <summary>Writes <paramref name="item"/>, which fails with the message for a graph that is too deep, and says how it ended.</summary>
    private static End Ended<TSource>(TSource item)
    {
        StringBuilder writer = new();
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper.Write(item, Target.To(writer)));

        Assert.Equal(TooDeep, error.Message);
        return new End(Opened(writer), error.InnerException is InsufficientExecutionStackException);
    }

    /// <summary>
    /// How each of <paramref name="writes"/> ends where little of the stack is left: some eight kilobytes more
    /// than what the runtime holds back when it calls a stack sufficient. That place is found by going down the
    /// stack, so it is the same whatever the size of the stack is, which an operating system may make larger than
    /// a thread asked for.
    /// </summary>
    private static List<End> EndsNearTheEndOfTheStack(params Func<End>[] writes)
    {
        List<End> ends = [];

        void Run()
        {
            foreach (Func<End> write in writes)
            {
                ends.Add(write());
            }
        }

        OnAThread(4 * 1024 * 1024, () =>
        {
            // Once where there is room, so that everything a write calls is compiled before it is called where there is little.
            Run();
            ends.Clear();
            Descend(Run);
        });

        Assert.Equal(writes.Length, ends.Count);
        return ends;
    }

    /// <summary>
    /// Goes down the stack a kilobyte at a time for as long as the runtime calls it sufficient, and runs
    /// <paramref name="action"/> on the way back, eight steps above the deepest. Gives how many steps are below this one.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Descend(Action action)
    {
        Span<byte> step = stackalloc byte[1024];
        step[0] = 1;

        int below = StackIsSufficient() ? Descend(action) + 1 : 0;

        if (below == 8)
        {
            action();
        }

        return below;
    }

    /// <summary>What a compiled write method asks the runtime at the levels where it looks at the stack.</summary>
    private static bool StackIsSufficient()
    {
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            return true;
        }
        catch (InsufficientExecutionStackException)
        {
            return false;
        }
    }

    /// <summary>What <paramref name="write"/> gives with <paramref name="bytes"/> less of the stack left.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static End Lower(int bytes, Func<End> write)
    {
        Span<byte> taken = stackalloc byte[bytes];
        End end = write();

        taken.Clear();
        return end;
    }

    /// <summary>What the writer holds once <paramref name="item"/> is written.</summary>
    private static StringBuilder Written<TSource>(TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => Mapper.Write(item, Target.To(writer)));
        return writer;
    }

    /// <summary>What the writer holds once the write of <paramref name="item"/> has failed with the message for a graph that is too deep.</summary>
    private static StringBuilder Refused<TSource>(TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => Fails(() => Mapper.Write(item, Target.To(writer))));
        return writer;
    }

    private static void Fails(Action write)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(write);

        Assert.Equal(TooDeep, error.Message);
    }

    /// <summary>
    /// As <see cref="Refused"/>, for a failure that passes rows on its way out: each row says which of its columns
    /// could not be written, and what began it is the innermost.
    /// </summary>
    private static StringBuilder RefusedInsideARow<TSource>(TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => FailsInsideARow(() => Mapper.Write(item, Target.To(writer))));
        return writer;
    }

    private static void FailsInsideARow(Action write) => FailsReported("Column 'Kids' (Object)", "Kids", write);

    /// <summary>
    /// As <see cref="Fails"/>, for a failure that a source reports on its way out: the exception says which of
    /// the source's values could not be written and under which name, and what began it is the innermost.
    /// </summary>
    private static void FailsReported(string value, string name, Action write)
    {
        DataException error = Assert.Throws<DataException>(write);

        Assert.StartsWith($"{value} could not be written as '{name}': ", error.Message);
        Assert.Equal(TooDeep, Assert.IsType<InvalidOperationException>(error.GetBaseException()).Message);
    }

    /// <summary>As <see cref="Refused"/>, for a failure that the source of <paramref name="item"/> reports for its value <paramref name="name"/>.</summary>
    private static StringBuilder RefusedReported<TSource>(string name, TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => FailsReported(name, name, () => Mapper.Write(item, Target.To(writer))));
        return writer;
    }

    /// <summary>Objects through a member of their own class, <paramref name="levels"/> of them, numbered from the outermost.</summary>
    private static Link Chain(int levels)
    {
        Link? link = null;

        for (int id = levels; id >= 1; id--)
        {
            link = new Link { Id = id, Next = link };
        }

        return link!;
    }

    private static Seventeen Wides(int levels)
    {
        Seventeen? wide = null;

        for (int level = levels; level >= 1; level--)
        {
            wide = new Seventeen { V16 = level, Next = wide };
        }

        return wide!;
    }

    /// <summary>Items of a source through a member of their own type, <paramref name="levels"/> of them, numbered from the outermost.</summary>
    private static Knot Strand(int levels)
    {
        Knot? knot = null;

        for (int id = levels; id >= 1; id--)
        {
            knot = new Knot { Id = id, Inner = knot };
        }

        return knot!;
    }

    /// <summary>
    /// Items of <paramref name="source"/> and the lists that hold them, <paramref name="levels"/> in all: an item,
    /// its list, an item of the source in that, and so on.
    /// </summary>
    private static Knot Knots(KnotSource source, int levels)
    {
        Knot? knot = null;
        List<SourceItem<Knot>>? kids = null;

        for (int level = levels - 1; level >= 0; level--)
        {
            if (level % 2 == 1)
            {
                kids = knot is null ? [] : [source.Item(knot)];
            }
            else
            {
                knot = new Knot { Id = level, Kids = kids };
            }
        }

        return knot!;
    }

    private static List<object> Lists(int levels)
    {
        List<object> list = [7];

        for (int level = 1; level < levels; level++)
        {
            list = [list];
        }

        return list;
    }

    private static object[] Arrays(int levels)
    {
        object[] array = [7];

        for (int level = 1; level < levels; level++)
        {
            array = [array];
        }

        return array;
    }

    private static Dictionary<string, object> Dictionaries(int levels)
    {
        Dictionary<string, object> dictionary = new() { ["x"] = 7 };

        for (int level = 1; level < levels; level++)
        {
            dictionary = new() { ["x"] = dictionary };
        }

        return dictionary;
    }

    private static Box Boxes(int levels)
    {
        Box box = new() { Value = 7 };

        for (int level = 1; level < levels; level++)
        {
            box = new Box { Value = box };
        }

        return box;
    }

    private static Shape Circles(int levels)
    {
        Circle circle = new() { Radius = levels };

        for (int level = levels - 1; level >= 1; level--)
        {
            circle = new Circle { Radius = level, Inner = circle };
        }

        return circle;
    }

    /// <summary>Objects and the lists that hold them, <paramref name="levels"/> in all: an object, its list, an object in that, and so on.</summary>
    private static Branch Branches(int levels)
    {
        Branch? branch = null;
        List<Branch>? twigs = null;

        for (int level = levels - 1; level >= 0; level--)
        {
            if (level % 2 == 1)
            {
                twigs = branch is null ? [] : [branch];
            }
            else
            {
                branch = new Branch { Twigs = twigs };
            }
        }

        return branch!;
    }

    /// <summary>Objects and the dictionaries that hold them under a key, <paramref name="levels"/> in all.</summary>
    private static Shelf Shelves(int levels)
    {
        Shelf? shelf = null;
        Dictionary<string, Shelf>? rows = null;

        for (int level = levels - 1; level >= 0; level--)
        {
            if (level % 2 == 1)
            {
                rows = shelf is null ? [] : new() { ["x"] = shelf };
            }
            else
            {
                shelf = new Shelf { Rows = rows };
            }
        }

        return shelf!;
    }

    /// <summary>An object, a list in it, a dictionary in that, an object in that, and so on: <paramref name="levels"/> in all, each held as an object.</summary>
    private static object Mixed(int levels)
    {
        object? inner = null;

        for (int level = levels - 1; level >= 0; level--)
        {
            inner = (level % 3) switch
            {
                0 => new Part { Inner = inner },
                1 => new List<object?> { inner },
                _ => new Dictionary<string, object?> { ["x"] = inner },
            };
        }

        return inner!;
    }

    /// <summary>Rows and the lists that hold them in a column, <paramref name="levels"/> in all: a row, its list, a row in that, and so on.</summary>
    private static DataRow Rows(DataTable table, int levels)
    {
        DataRow? row = null;
        List<object>? kids = null;

        for (int level = levels - 1; level >= 0; level--)
        {
            if (level % 2 == 1)
            {
                kids = row is null ? [] : [row];
            }
            else
            {
                row = table.Rows.Add(level, (object?)kids ?? DBNull.Value);
            }
        }

        return row!;
    }

    private static DataTable Table()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Kids", typeof(object));
        return table;
    }

    /// <summary>
    /// A table with a row for each of <paramref name="levels"/>: the row, with the lists inside one another in its
    /// column, is that many levels deep.
    /// </summary>
    private static DataTable RowsOfLists(params int[] levels)
    {
        DataTable table = Table();

        foreach (int deep in levels)
        {
            table.Rows.Add(deep, Lists(deep - 1));
        }

        return table;
    }

    /// <summary>A sequence that is not in memory and is handed out without waiting, so that a write of it stays on the thread that began it.</summary>
    private static async IAsyncEnumerable<T> Stream<T>(IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            await Task.CompletedTask;
            yield return item;
        }
    }

    private static IEnumerable<T> OneAtATime<T>(IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            yield return item;
        }
    }

    [Fact]
    public void AChainOfObjectsAThousandDeepIsWrittenAndOneMoreIsNot()
    {
        StringBuilder written = Written(Chain(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.StartsWith("{Id=1;Next:{Id=2;Next:{Id=3;", written.ToString());
        Assert.Contains("Next:{Id=1000;}", written.ToString());
        Assert.EndsWith(new string('}', Limit), written.ToString());

        StringBuilder refused = Refused(Chain(Limit + 1));

        Assert.Equal(Limit, Opened(refused));
        Assert.EndsWith("Next:{Id=1000;", refused.ToString());
    }

    [Fact]
    public void ObjectsOfManyValuesAThousandDeepAreWrittenAndOneMoreIsNot()
    {
        StringBuilder written = Written(Wides(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.Contains("V16=1;", written.ToString());
        Assert.Contains("V16=1000;", written.ToString());

        StringBuilder refused = Refused(Wides(Limit + 1));

        Assert.Equal(Limit, Opened(refused));
        Assert.DoesNotContain("V16=1001;", refused.ToString());

        Seventeen cycle = new();
        cycle.Next = cycle;

        Assert.Equal(Limit, Opened(Refused(cycle)));
        OnAThread(256 * 1024, () => Fails(() => Mapper.Write(cycle, Target.To(new StringBuilder()))));
    }

    [Fact]
    public void TheStackIsLookedAtOnEveryLevelOfAnObjectOfMoreThanSixteenValuesAndAtEverySixteenthOfAnyOther()
    {
        Sixteen narrow = new();
        narrow.Next = narrow;

        Seventeen wide = new();
        wide.Next = wide;

        // The same write with a little less of the stack each time, so that the level at which the stack ends it moves.
        int[] less = [.. Enumerable.Range(0, 32).Select(step => step * 40)];

        List<End> narrows = EndsNearTheEndOfTheStack([.. less.Select(bytes => (Func<End>)(() => Lower(bytes, () => Ended(narrow))))]);
        List<End> wides = EndsNearTheEndOfTheStack([.. less.Select(bytes => (Func<End>)(() => Lower(bytes, () => Ended(wide))))]);

        Assert.All(narrows, end =>
        {
            Assert.True(end.ByTheStack);
            Assert.Equal(0, end.Opened % 16);
        });

        // A level that is no 16th ends a write only where every level looks.
        Assert.All(wides, end => Assert.True(end.ByTheStack));
        Assert.Contains(wides, end => end.Opened % 16 != 0);
    }

    [Fact]
    public void ListsInsideListsAThousandDeepAreWrittenAndOneMoreIsNot()
    {
        Assert.Equal(new string('[', Limit) + "7;" + new string(']', Limit), Written(Lists(Limit)).ToString());
        Assert.Equal(new string('[', Limit), Refused(Lists(Limit + 1)).ToString());
    }

    [Fact]
    public void ArraysInsideArraysAThousandDeepAreWrittenAndOneMoreIsNot()
    {
        Assert.Equal(new string('[', Limit) + "7;" + new string(']', Limit), Written(Arrays(Limit)).ToString());
        Assert.Equal(new string('[', Limit), Refused(Arrays(Limit + 1)).ToString());
    }

    [Fact]
    public void DictionariesInsideDictionariesAThousandDeepAreWrittenAndOneMoreIsNot()
    {
        StringBuilder written = Written(Dictionaries(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.StartsWith("{x:{x:{", written.ToString());
        Assert.EndsWith("x:{x=7;" + new string('}', Limit), written.ToString());

        StringBuilder refused = Refused(Dictionaries(Limit + 1));

        Assert.Equal(Limit, Opened(refused));
        Assert.EndsWith("x:{x:{", refused.ToString());
    }

    [Fact]
    public void ValuesDeclaredAsObjectAThousandDeepAreWrittenAndOneMoreIsNot()
    {
        StringBuilder written = Written(Boxes(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.EndsWith("Value:{Value=7;" + new string('}', Limit), written.ToString());

        Assert.Equal(Limit, Opened(Refused(Boxes(Limit + 1))));
    }

    [Fact]
    public void AnItemDeclaredAsObjectIsCountedAsTheClassItIs()
    {
        Assert.Equal(Limit, Opened(Written<object>(Chain(Limit))));
        Assert.Equal(Limit, Opened(Refused<object>(Chain(Limit + 1))));
    }

    [Fact]
    public void AMemberDeclaredAsItsBaseClassCounts()
    {
        StringBuilder written = Written(Circles(Limit));

        Assert.Equal("{" + string.Concat(Enumerable.Repeat("Inner:{", Limit - 1)) + new string('}', Limit), written.ToString());
        Assert.Equal(Limit, Opened(Refused(Circles(Limit + 1))));
    }

    [Fact]
    public void ObjectsAndTheListsThatHoldThemCountTogether()
    {
        StringBuilder written = Written(Branches(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.Equal(Limit / 2, written.ToString().Count(mark => mark == '['));
        Assert.StartsWith("{Twigs:[{Twigs:[{", written.ToString());

        StringBuilder refused = Refused(Branches(Limit + 1));

        Assert.Equal(Limit, Opened(refused));
        Assert.EndsWith("{Twigs:[", refused.ToString());
    }

    [Fact]
    public void ObjectsAndTheDictionariesThatHoldThemCountTogether()
    {
        StringBuilder written = Written(Shelves(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.StartsWith("{Rows:{x:{Rows:{x:{", written.ToString());

        StringBuilder refused = Refused(Shelves(Limit + 1));

        Assert.Equal(Limit, Opened(refused));
        Assert.EndsWith("x:{Rows:{", refused.ToString());
    }

    [Fact]
    public void AnObjectAListAndADictionaryHeldAsObjectsCountTogether()
    {
        StringBuilder written = Written(Mixed(Limit));

        Assert.Equal(Limit, Opened(written));
        Assert.StartsWith("{Inner:[{x:{Inner:[{x:{", written.ToString());

        Assert.Equal(Limit, Opened(Refused(Mixed(Limit + 1))));
        Assert.Equal(Limit, Opened(Refused(Mixed(Limit + 2))));
        Assert.Equal(Limit, Opened(Refused(Mixed(Limit + 3))));
    }

    [Fact]
    public void ARowInsideAListInsideAnObjectCountsWithThem()
    {
        using DataTable table = Table();

        // The object and its list are two levels; the rows and the lists in their column are the rest.
        StringBuilder written = Written(new Batch { Rows = [Rows(table, Limit - 2)] });

        Assert.Equal(Limit, Opened(written));
        Assert.StartsWith("{Rows:[{Id=0;Kids:[{Id=2;Kids:[{Id=4;", written.ToString());

        StringBuilder refused = RefusedInsideARow(new Batch { Rows = [Rows(table, Limit - 1)] });

        Assert.Equal(Limit, Opened(refused));
        Assert.EndsWith("Kids:[{Id=996;Kids:[", refused.ToString());
    }

    [Fact]
    public void ARowThatHoldsItselfFailsAfterAThousandLevels()
    {
        using DataTable table = Table();
        DataRow row = table.Rows.Add(1, DBNull.Value);
        row["Kids"] = new List<object> { row };

        Assert.Equal(Limit, Opened(RefusedInsideARow(row)));
    }

    [Fact]
    public void AGraphThatContainsItselfFailsAfterExactlyAThousandLevels()
    {
        Link link = new() { Id = 1 };
        link.Next = new Link { Id = 2, Next = link };

        List<object> list = [];
        list.Add(list);

        object[] array = new object[1];
        array[0] = array;

        Dictionary<string, object> dictionary = [];
        dictionary["x"] = dictionary;

        Box box = new();
        box.Value = new List<object> { new Dictionary<string, object> { ["x"] = box } };

        Assert.Equal(Limit, Opened(Refused(link)));
        Assert.Equal(new string('[', Limit), Refused(list).ToString());
        Assert.Equal(new string('[', Limit), Refused(array).ToString());
        Assert.Equal("{" + string.Concat(Enumerable.Repeat("x:{", Limit - 1)), Refused(dictionary).ToString());
        Assert.Equal(Limit, Opened(Refused(box)));
        Assert.Equal("{Items:" + new string('[', Limit - 1), Refused(new { Items = list }).ToString());
    }

    [Fact]
    public void AGraphThatContainsItselfFailsOnAThreadThatAsksForASmallStackToo()
    {
        Link link = new();
        link.Next = link;

        List<object> list = [];
        list.Add(list);

        Dictionary<string, object> dictionary = [];
        dictionary["x"] = dictionary;

        // What ends these is the stack where the thread is given the 256 KB it asks for, and the limit where the operating system gives it more.
        OnAThread(256 * 1024, () =>
        {
            Fails(() => Mapper.Write(link, Target.To(new StringBuilder())));
            Fails(() => Mapper.Write(list, Target.To(new StringBuilder())));
            Fails(() => Mapper.Write(dictionary, Target.To(new StringBuilder())));
            Fails(() => Mapper.Write(new { Items = list }, Target.To(new StringBuilder())));
        });
    }

    [Fact]
    public void WhereLittleOfTheStackIsLeftTheStackEndsAWriteBeforeTheLimitDoes()
    {
        Link link = new();
        link.Next = link;

        List<object> list = [];
        list.Add(list);

        Dictionary<string, object> dictionary = [];
        dictionary["x"] = dictionary;

        var holder = new { Items = list };

        List<End> ends = EndsNearTheEndOfTheStack(() => Ended(link), () => Ended(list), () => Ended(dictionary), () => Ended(holder));

        // The stack is looked at for the outermost item and at every 16th level, so one of those is where the write ends.
        Assert.All(ends, end =>
        {
            Assert.True(end.ByTheStack);
            Assert.True(end.Opened < Limit);
            Assert.Equal(0, end.Opened % 16);
        });
    }

    [Fact]
    public void TheItemsOfASequenceEachStartAtTheOutermostLevel()
    {
        List<Link> items = [.. Enumerable.Range(0, 5000).Select(_ => Chain(3))];
        StringBuilder inMemory = new();
        StringBuilder oneAtATime = new();

        Assert.Equal(5000, Mapper.WriteAll(items, Target.To(inMemory)));
        Assert.Equal(5000, Mapper.WriteAll(OneAtATime(items), Target.To(oneAtATime)));

        Assert.Equal(1 + (5000 * 3), Opened(inMemory));
        Assert.Equal(inMemory.ToString(), oneAtATime.ToString());
    }

    [Fact]
    public async Task TheItemsOfAStreamEachStartAtTheOutermostLevel()
    {
        List<Link> items = [.. Enumerable.Range(0, 5000).Select(_ => Chain(3))];
        StringBuilder writer = new();

        Assert.Equal(5000, await Mapper.WriteAllAsync(FrontKit.Async(items), Target.To(writer)));

        Assert.Equal(1 + (5000 * 3), Opened(writer));
    }

    [Fact]
    public void AnItemOfASequenceMayBeAThousandDeepWhateverTheSequenceIs()
    {
        List<Link> deepest = [Chain(Limit), Chain(Limit), Chain(Limit)];
        List<Link> deeper = [Chain(3), Chain(Limit + 1)];
        using DataTable table = Table();
        Rows(table, Limit);

        OnAWideStack(() =>
        {
            // The collection around the items is no level of theirs: a list, an array, a sequence that is handed out, a stream, the rows of a table.
            foreach (Func<List<Link>, StringBuilder, long> write in new Func<List<Link>, StringBuilder, long>[]
            {
                (items, writer) => Mapper.WriteAll(items, Target.To(writer)),
                (items, writer) => Mapper.WriteAll(items.ToArray(), Target.To(writer)),
                (items, writer) => Mapper.WriteAll(OneAtATime(items), Target.To(writer)),
                (items, writer) => Mapper.WriteAll<IEnumerable<object>, long>(items, Target.To(writer)),
                (items, writer) => Mapper.WriteAllAsync(Stream(items), Target.To(writer)).GetAwaiter().GetResult(),
                (items, writer) => Mapper.WriteAllAsync(items, Target.To(writer)).GetAwaiter().GetResult(),
            })
            {
                StringBuilder written = new();

                Assert.Equal(3, write(deepest, written));
                Assert.Equal(1 + (3 * Limit), Opened(written));

                StringBuilder refused = new();

                Fails(() => write(deeper, refused));
                Assert.Equal(1 + 3 + Limit, Opened(refused));
            }

            StringBuilder rows = new();

            // The table holds one chain of rows and lists: its first row is a thousand levels, and every later row is less.
            Assert.Equal(Limit / 2, Mapper.WriteAll(table, Target.To(rows)));
            Assert.StartsWith("[{Id=998;Kids:[]}{Id=996;Kids:[{Id=998;Kids:[]}]}", rows.ToString());
            Assert.EndsWith("{Id=998;Kids:[" + string.Concat(Enumerable.Repeat("]}", Limit / 2)) + "]", rows.ToString());
        });
    }

    [Fact]
    public void AMethodForALoopOfOnesOwnStartsEachItemAtTheOutermostLevel()
    {
        OnAWideStack(() =>
        {
            Action<Link, StringBuilder> write = Target.For<Link>();
            StringBuilder writer = new();

            for (int item = 0; item < 3; item++)
            {
                write(Chain(Limit), writer);
            }

            Assert.Equal(3 * Limit, Opened(writer));
            Fails(() => write(Chain(Limit + 1), writer));
            Assert.Equal(4 * Limit, Opened(writer));
            Assert.Same(write, Target.For<Link>());

            Assert.True(Target.TryFor(out Action<Link, StringBuilder>? asked));
            Assert.Same(write, asked);
        });
    }

    [Fact]
    public void AMethodForTheShapeOfASampleStartsEachItemAtTheOutermostLevel()
    {
        OnAWideStack(() =>
        {
            // An item declared as an object: the method is that of the class the sample has.
            Action<object, StringBuilder> byClass = Target.For<object>(Chain(1));
            StringBuilder objects = new();

            byClass(Chain(Limit), objects);
            byClass(Chain(Limit), objects);

            Assert.Equal(2 * Limit, Opened(objects));
            Fails(() => byClass(Chain(Limit + 1), objects));
            Assert.Equal(3 * Limit, Opened(objects));

            // A row of a table: two rows a thousand levels deep, and one that is a level deeper.
            using DataTable table = RowsOfLists(Limit, Limit, Limit + 1);
            Action<DataRow, StringBuilder> ofRow = Target.For(table.Rows[0]);
            StringBuilder rows = new();

            ofRow(table.Rows[0], rows);
            ofRow(table.Rows[1], rows);

            Assert.Equal(2 * Limit, Opened(rows));
            FailsInsideARow(() => ofRow(table.Rows[2], rows));
            Assert.Equal(3 * Limit, Opened(rows));

            // The row a reader is on, read through the reader's class and through the interface.
            using DbDataReader reader = table.CreateDataReader();
            using DbDataReader inner = table.CreateDataReader();
            IDataReader plain = new PlainReader(inner);

            EachRow(reader, Target.For(reader));
            EachRow(plain, Target.For(plain));
        });

        static void EachRow<TReader>(TReader reader, Action<TReader, StringBuilder> write)
            where TReader : IDataReader
        {
            StringBuilder writer = new();

            Assert.True(reader.Read());
            write(reader, writer);
            Assert.True(reader.Read());
            write(reader, writer);

            Assert.Equal(2 * Limit, Opened(writer));
            Assert.True(reader.Read());
            FailsInsideARow(() => write(reader, writer));
            Assert.Equal(3 * Limit, Opened(writer));
        }
    }

    [Fact]
    public void TheRowsOfAReaderEachStartAtTheOutermostLevel()
    {
        OnAWideStack(() =>
        {
            // Every remaining row of a reader, read through its class, through the interface, and without blocking.
            foreach (Func<DbDataReader, StringBuilder, long> write in new Func<DbDataReader, StringBuilder, long>[]
            {
                (reader, writer) => Mapper.WriteAll(reader, Target.To(writer)),
                (reader, writer) => Mapper.WriteAll<IDataReader, long>(new PlainReader(reader), Target.To(writer)),
                (reader, writer) => Mapper.WriteAllAsync(reader, Target.To(writer)).GetAwaiter().GetResult(),
            })
            {
                using DataTable deepest = RowsOfLists(Limit, Limit, Limit);
                using DbDataReader all = deepest.CreateDataReader();
                StringBuilder written = new();

                Assert.Equal(3, write(all, written));
                Assert.Equal(1 + (3 * Limit), Opened(written));

                using DataTable deeper = RowsOfLists(3, Limit + 1);
                using DbDataReader some = deeper.CreateDataReader();
                StringBuilder refused = new();

                FailsInsideARow(() => write(some, refused));
                Assert.Equal(1 + 3 + Limit, Opened(refused));
            }
        });
    }

    [Fact]
    public void AnItemOfASourceOfOnesOwnInsideAnotherIsHandedTheDepthItIsAt()
    {
        KnotSource source = new();

        // An item and the list of items in it are two levels: each item in the list is written through the source it carries.
        StringBuilder written = Written(source.Item(Knots(source, Limit)));

        Assert.Equal(Limit, Opened(written));
        Assert.StartsWith("{Id=0;Kids:[{Id=2;Kids:[{Id=4;", written.ToString());

        StringBuilder refused = RefusedReported("Kids", source.Item(Knots(source, Limit + 1)));

        Assert.Equal(Limit, Opened(refused));
        Assert.EndsWith("{Id=998;Kids:[", refused.ToString());

        Knot knot = new() { Id = 1 };
        knot.Kids = [source.Item(knot)];

        Assert.Equal(string.Concat(Enumerable.Repeat("{Id=1;Kids:[", Limit / 2)), RefusedReported("Kids", source.Item(knot)).ToString());
    }

    [Fact]
    public void TheItemsOfASourceOfOnesOwnEachStartAtTheOutermostLevel()
    {
        KnotSource source = new();

        OnAWideStack(() =>
        {
            StringBuilder written = new();

            Assert.Equal(3, Mapper.WriteAll(source.Items([Strand(Limit), Strand(Limit), Strand(Limit)]), Target.To(written)));
            Assert.Equal(1 + (3 * Limit), Opened(written));
            Assert.StartsWith("[{Id=1;Inner:{Id=2;Inner:{Id=3;", written.ToString());

            StringBuilder refused = new();

            FailsReported("Inner", "Inner", () => Mapper.WriteAll(source.Items([Strand(3), Strand(Limit + 1)]), Target.To(refused)));
            Assert.Equal(1 + 3 + Limit, Opened(refused));

            // The method the source gives for a loop of one's own.
            Action<Knot, StringBuilder> write = source.For(Target);
            StringBuilder looped = new();

            write(Strand(Limit), looped);
            write(Strand(Limit), looped);

            Assert.Equal(2 * Limit, Opened(looped));
            FailsReported("Inner", "Inner", () => write(Strand(Limit + 1), looped));
            Assert.Equal(3 * Limit, Opened(looped));
            Assert.Same(write, source.For(Target));
        });
    }

    [Fact]
    public void AWriteThatAPutStartsCountsFromItsOwnItem()
    {
        Relaying relaying = new();
        Crate crate = new() { Parcel = new Parcel(Chain(Limit)) };

        for (int level = 1; level < Limit; level++)
        {
            crate = new Crate { Next = crate };
        }

        OnAWideStack(() =>
        {
            // A thousand levels down, a put writes an item that is a thousand levels deep itself.
            StringBuilder written = new();
            Mapper.Write(crate, relaying.To(written));

            Assert.Equal(2 * Limit, Opened(written));
            Assert.StartsWith("{Next:{Next:{", written.ToString());
            Assert.Contains("Next:{Parcel>{Id=1;Next:{Id=2;", written.ToString());
            Assert.EndsWith("Next:{Id=1000;" + new string('}', 2 * Limit), written.ToString());

            StringBuilder refused = new();

            Fails(() => Mapper.Write(new Crate { Parcel = new Parcel(Chain(Limit + 1)) }, relaying.To(refused)));
            Assert.Equal(1 + Limit, Opened(refused));
        });
    }

    [Fact]
    public void ThroughTheJsonTargetAThousandLevelsAreWrittenAndTheNextIsRefusedWithTheSameMessage()
    {
        Link cycle = new() { Id = 1 };
        cycle.Next = cycle;

        OnAWideStack(() =>
        {
            string text = Mapper.Write(Chain(Limit), Json.ToText());

            Assert.Equal(Limit, text.Count(mark => mark == '{'));
            Assert.StartsWith("""{"Id":1,"Next":{"Id":2,"Next":{""", text);
            Assert.EndsWith("""{"Id":1000,"Next":null""" + new string('}', Limit), text);

            // Arrays and dictionaries are levels as objects are, to the library and to the writer.
            string arrays = new string('[', Limit) + "7" + new string(']', Limit);

            Assert.Equal(arrays, Mapper.Write(Lists(Limit), Json.ToText()));
            Assert.Equal(arrays, Encoding.UTF8.GetString(Mapper.Write(Arrays(Limit), Json.ToUtf8())));
            Assert.Equal(
                string.Concat(Enumerable.Repeat("""{"x":""", Limit)) + "7" + new string('}', Limit),
                Mapper.Write(Dictionaries(Limit), Json.ToText()));
            Assert.Equal(Limit, Mapper.Write(Mixed(Limit), Json.ToText()).Count(mark => mark is '{' or '['));

            // The library's check comes before the writer is told to open the level, and the writer has no lower limit of its own.
            Fails(() => Mapper.Write(Chain(Limit + 1), Json.ToText()));
            Fails(() => Mapper.Write(cycle, Json.ToText()));
            Fails(() => Mapper.Write(Lists(Limit + 1), Json.ToUtf8()));
            Fails(() => Mapper.Write(Arrays(Limit + 1), Json.ToText()));
            Fails(() => Mapper.Write(Dictionaries(Limit + 1), Json.ToText()));
            Fails(() => Mapper.Write(Mixed(Limit + 1), Json.ToText()));
        });
    }

    [Fact]
    public void ThroughTheJsonTargetAnItemOfWriteAllMayBeAThousandDeepAndTheNextLevelIsRefusedWithTheSameMessage()
    {
        OnAWideStack(() =>
        {
            // The writer counts the array around the items and the library does not: the writer the library makes is allowed that one level more.
            string text = Mapper.WriteAll(new List<Link> { Chain(Limit), Chain(Limit) }, Json.ToText());

            Assert.Equal(2 * Limit, text.Count(mark => mark == '{'));
            Assert.StartsWith("""[{"Id":1,"Next":{"Id":2,"Next":{""", text);
            Assert.EndsWith("""{"Id":1000,"Next":null""" + new string('}', Limit) + "]", text);

            Fails(() => Mapper.WriteAll(new List<Link> { Chain(Limit + 1) }, Json.ToText()));
            Fails(() => Mapper.WriteAll(new List<Link> { Chain(3), Chain(Limit + 1) }, Json.ToUtf8()));

            // The same for the items of a stream, written to a stream.
            using MemoryStream sent = new();

            Assert.Equal(2, Mapper.WriteAllAsync(Stream([Chain(Limit), Chain(Limit)]), Json.To(sent)).GetAwaiter().GetResult());
            Assert.Equal(text, Encoding.UTF8.GetString(sent.ToArray()));

            Fails(() => Mapper.WriteAllAsync(Stream([Chain(Limit + 1)]), Json.To(new MemoryStream())).GetAwaiter().GetResult());
        });
    }
}
