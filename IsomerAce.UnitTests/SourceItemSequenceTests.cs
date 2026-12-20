using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source that converts an item to a struct that <c>foreach</c> takes gets lists, arrays, sets and dictionaries
/// from it without boxing the struct or allocating a struct enumerator.
/// </summary>
public sealed class SourceItemSequenceTests
{
    /// <summary>Which of the struct sequences a source registers.</summary>
    public enum SequenceKind
    {
        Counted,
        Queue,
    }

    internal sealed class Lists
    {
        public List<int>? List { get; set; }

        public int[]? Array { get; set; }

        public HashSet<int>? Set { get; set; }

        public IEnumerable<int>? Sequence { get; set; }

        public List<CellNode?>? Nodes { get; set; }

        public Dictionary<string, int>? Counts { get; set; }

        public Dictionary<string, CellNode?>? Nodes2 { get; set; }
    }

    private sealed class RunSource : BareCellSource
    {
        public RunSource(SequenceKind form, SequenceCounts? counts = null)
        {
            Counts = counts ?? new SequenceCounts();

            if (form == SequenceKind.Counted)
            {
                Convert<Cell, CellRun>(cell => new CellRun(CellReads.Items(cell), Counts));
                Convert<Cell, CellPairs>(cell => new CellPairs(CellReads.Entries(cell), Counts));
            }
            else
            {
                Convert<Cell, CellQueue>(cell => new CellQueue(CellReads.Items(cell), Counts));
                Convert<Cell, CellPairQueue>(cell => new CellPairQueue(CellReads.Entries(cell), Counts));
            }
        }

        public SequenceCounts Counts { get; }
    }

    private static Cell Record(params (string Name, Cell Value)[] members) => Cell.Record(members);

    private static Cell Ints(params long[] numbers) => Cell.List([.. numbers.Select(Cell.Number)]);

    public static TheoryData<SequenceKind> Forms => new() { SequenceKind.Counted, SequenceKind.Queue };

    // ---- what is built

    [Theory]
    [MemberData(nameof(Forms))]
    public void AListAnArrayAndASetAreBuiltFromAStructSequence(SequenceKind form)
    {
        RunSource source = new(form);

        Lists lists = Mapper<Lists>.Map(source.Item(Record(("list", Ints(1, 2, 3)), ("array", Ints(4, 5)), ("set", Ints(6, 6, 7)))))!;

        Assert.Equal([1, 2, 3], lists.List);
        Assert.Equal([4, 5], lists.Array!);
        Assert.Equal([6, 7], lists.Set!.Order());
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void AnEmptySequenceGivesAnEmptyCollection(SequenceKind form)
    {
        Lists lists = Mapper<Lists>.Map(new RunSource(form).Item(Record(("list", Ints()), ("array", Ints()), ("set", Ints()))))!;

        Assert.Empty(lists.List!);
        Assert.Empty(lists.Array!);
        Assert.Empty(lists.Set!);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void ASequenceWantedAsAnInterfaceIsBuiltAsAList(SequenceKind form)
    {
        Lists lists = Mapper<Lists>.Map(new RunSource(form).Item(Record(("sequence", Ints(1, 2)))))!;

        Assert.Equal([1, 2], lists.Sequence);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void AListOfObjectsIsBuiltFromAStructSequence(SequenceKind form)
    {
        Lists lists = Mapper<Lists>.Map(new RunSource(form).Item(Record(("nodes", Cell.List(
            Record(("name", Cell.Text("a"))), Cell.Null, Record(("name", Cell.Text("b"))))))))!;

        Assert.Equal(["a", null, "b"], lists.Nodes!.Select(node => node?.Name));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void AListAsTheRootIsBuiltFromAStructSequence(SequenceKind form)
    {
        RunSource source = new(form);

        Assert.Equal([1, 2], Mapper<List<int>>.Map(source.Item(Ints(1, 2))));
        Assert.Equal([3], Mapper<int[]>.Map(source.Item(Ints(3))));
        Assert.Equal([1, 2], Mapper<List<int>>.MapAll(source.Items([Ints(1), Ints(2)])).Select(list => list[0]));
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void ADictionaryIsBuiltFromAStructSequenceOfEntries(SequenceKind form)
    {
        Lists lists = Mapper<Lists>.Map(new RunSource(form).Item(Record(
            ("counts", Record(("a", Cell.Number(1)), ("b", Cell.Number(2)), ("a", Cell.Number(3)))),
            ("nodes2", Record(("n", Record(("name", Cell.Text("x")))))))))!;

        Assert.Equal(new Dictionary<string, int> { ["a"] = 3, ["b"] = 2 }, lists.Counts);
        Assert.Equal("x", lists.Nodes2!["n"]!.Name);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void ASequenceThatTheConversionFailsToMakeIsAMemberFailure(SequenceKind form)
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Lists>.Map(new RunSource(form).Item(Record(("list", Cell.Number(1))))));

        Assert.Contains("Property 'list' could not be read into Lists.List", failure.Message);
        Assert.Contains("A list is wanted, and this is a Number.", failure.Message);
    }

    // ---- failures

    [Theory]
    [MemberData(nameof(Forms))]
    public void AFailingElementIsNamedByItsPlace(SequenceKind form)
    {
        Cell items = Cell.List(Cell.Number(1), Cell.Number(2), Cell.Text("x"));

        DataException list = Assert.Throws<DataException>(() => Mapper<Lists>.Map(new RunSource(form).Item(Record(("list", items)))));
        DataException array = Assert.Throws<DataException>(() => Mapper<Lists>.Map(new RunSource(form).Item(Record(("array", items)))));
        DataException set = Assert.Throws<DataException>(() => Mapper<Lists>.Map(new RunSource(form).Item(Record(("set", items)))));

        foreach (DataException failure in new[] { list, array, set })
        {
            Assert.Contains("The element at index 2 could not be read as Int32: A number is wanted, and this is a Text.", failure.Message);
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void AFailingEntryIsNamedByItsKey(SequenceKind form)
    {
        DataException failure = Assert.Throws<DataException>(
            () => Mapper<Lists>.Map(new RunSource(form).Item(Record(("counts", Record(("a", Cell.Number(1)), ("b", Cell.Text("x"))))))));

        Assert.Contains("The entry 'b' could not be read as Int32: A number is wanted, and this is a Text.", failure.Message);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void AnEnumeratorThatThrowsWhileItIsReadNamesTheElementItWasAt(SequenceKind form)
    {
        SequenceCounts counts = new() { FailAt = 2 };
        RunSource source = new(form, counts);
        Cell items = Ints(1, 2, 3, 4);

        DataException list = Assert.Throws<DataException>(() => Mapper<Lists>.Map(source.Item(Record(("list", items)))));
        DataException array = Assert.Throws<DataException>(() => Mapper<Lists>.Map(source.Item(Record(("array", items)))));
        DataException set = Assert.Throws<DataException>(() => Mapper<Lists>.Map(source.Item(Record(("set", items)))));

        foreach (DataException failure in new[] { list, array, set })
        {
            Assert.Contains("The element at index 2 could not be read as Int32: ", failure.Message);
            Assert.Contains("broke", failure.Message);
        }

        Assert.Equal(3, counts.Opened);
        Assert.Equal(counts.Opened, counts.Disposed);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void AnEnumeratorOfEntriesThatThrowsNamesTheKeyLastReadOrNone(SequenceKind form)
    {
        Cell entries = Record(("a", Cell.Number(1)), ("b", Cell.Number(2)));

        SequenceCounts later = new() { FailAt = 1 };
        DataException afterOne = Assert.Throws<DataException>(() => Mapper<Lists>.Map(new RunSource(form, later).Item(Record(("counts", entries)))));

        SequenceCounts first = new() { FailAt = 0 };
        DataException none = Assert.Throws<DataException>(() => Mapper<Lists>.Map(new RunSource(form, first).Item(Record(("counts", entries)))));

        Assert.Contains("The entry 'a' could not be read as Int32: ", afterOne.Message);
        Assert.Contains("The entries could not be read: ", none.Message);
        Assert.Equal(1, later.Disposed);
        Assert.Equal(1, first.Disposed);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void TheEnumeratorIsDisposedWhetherOrNotAnElementFails(SequenceKind form)
    {
        SequenceCounts counts = new();
        RunSource source = new(form, counts);

        Mapper<Lists>.Map(source.Item(Record(("list", Ints(1, 2)), ("array", Ints(3)), ("set", Ints(4)), ("counts", Record(("a", Cell.Number(1)))))));

        Assert.Equal(4, counts.Opened);
        Assert.Equal(4, counts.Disposed);

        Assert.Throws<DataException>(() => Mapper<Lists>.Map(source.Item(Record(("list", Cell.List(Cell.Number(1), Cell.Text("x")))))));
        Assert.Throws<DataException>(() => Mapper<Lists>.Map(source.Item(Record(("counts", Record(("a", Cell.Text("x"))))))));

        Assert.Equal(6, counts.Opened);
        Assert.Equal(6, counts.Disposed);
    }

    // ---- a value that is the struct sequence itself

    [Fact]
    public void AValueThatIsAStructSequenceIsEnumeratedAsItIs()
    {
        HeldSource source = new();

        Lists lists = Mapper<Lists>.Map(source.Item(Cell.Null))!;

        Assert.Equal([5, 6], lists.List);
        Assert.Equal([5, 6], lists.Array!);
        Assert.Equal(new Dictionary<string, int> { ["k"] = 8 }, lists.Counts);
    }

    private sealed class HeldSource : Source<Cell>
    {
        public HeldSource() => Convert<Cell, int>(static cell => checked((int)(long)cell.Payload!));

        public override bool PrefixedValues => false;

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => names[0] switch
            {
                "List" or "Array" => Of<CellRun>(static _ => new CellRun([Cell.Number(5), Cell.Number(6)], null), names[0]),
                "Counts" => Of<CellPairs>(static _ => new CellPairs([new("k", Cell.Number(8))], null), names[0]),
                _ => null,
            };
    }

    // ---- the registration order, and the interface form

    /// <summary>A source with a sequence of each form, registered in the order given.</summary>
    private sealed class OrderedSource : Source<Cell>
    {
        public OrderedSource(bool structFirst)
        {
            Convert<Cell, int>(static cell => checked((int)(long)cell.Payload!));

            if (structFirst)
            {
                Convert<Cell, CellRun>(static _ => new CellRun([Cell.Number(1)], null));
                Convert<Cell, IEnumerable<Cell>>(static _ => new[] { Cell.Number(2) });
            }
            else
            {
                Convert<Cell, IEnumerable<Cell>>(static _ => new[] { Cell.Number(2) });
                Convert<Cell, CellRun>(static _ => new CellRun([Cell.Number(1)], null));
            }
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names) => null;
    }

    [Fact]
    public void TheFirstRegisteredConversionThatMakesASequenceIsTheSequence()
    {
        Assert.Equal([1], Mapper<List<int>>.Map(new OrderedSource(structFirst: true).Item(Cell.Null)));
        Assert.Equal([2], Mapper<List<int>>.Map(new OrderedSource(structFirst: false).Item(Cell.Null)));
    }

    [Fact]
    public void ASourceThatRegistersTheInterfaceFormIsAsBefore()
    {
        PlainCellSource source = new();

        Assert.Equal([1, 2], Mapper<List<int>>.Map(source.Item(Ints(1, 2))));
        Assert.Equal([1, 2], Mapper<int[]>.Map(source.Item(Ints(1, 2))));
        Assert.Equal([1, 2], Mapper<HashSet<int>>.Map(source.Item(Ints(1, 2)))!.Order());
    }

#if NET
    // ---- what it costs

    internal sealed class Order
    {
        public List<int>? Numbers { get; set; }
    }

    /// <summary>A source of cells that reads nothing the test would count: no list of what it looked at.</summary>
    private sealed class LeanSource : Source<Cell>
    {
        public LeanSource(bool structs)
        {
            Convert<Cell, int>(static cell => checked((int)(long)cell.Payload!));

            if (structs)
            {
                Convert<Cell, CellRun>(static cell => new CellRun(CellReads.Items(cell), null));
            }
            else
            {
                Convert<Cell, IEnumerable<Cell>>(static cell => CellReads.Items(cell));
            }
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names) => Try<string, Cell>(Member, names[0], names[0]);

        private static bool Member(Cell item, string name, out Cell value)
        {
            if (item.Kind == CellKind.Record)
            {
                foreach ((string key, Cell member) in ((string Name, Cell Value)[])item.Payload!)
                {
                    if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = member;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }
    }

    private static Order ByHand(Cell cell)
    {
        Order order = new();

        foreach ((string key, Cell member) in ((string Name, Cell Value)[])cell.Payload!)
        {
            if (string.Equals(key, "Numbers", StringComparison.OrdinalIgnoreCase))
            {
                Cell[] items = (Cell[])member.Payload!;
                List<int> numbers = new(items.Length);

                foreach (Cell item in items)
                {
                    numbers.Add(checked((int)(long)item.Payload!));
                }

                order.Numbers = numbers;
                break;
            }
        }

        return order;
    }

    /// <summary>
    /// What one call allocates on this thread: the smallest count over many calls, made after calls that compile what it uses.
    /// The runtime's count of the bytes of a thread sometimes holds more than the call made, when other tests run on other
    /// threads; it never holds less.
    /// </summary>
    private static long Allocated(Func<Cell, Order> map, Cell cell)
    {
        for (int i = 0; i < 200; i++)
        {
            map(cell);
        }

        long smallest = long.MaxValue;

        for (int i = 0; i < 1000; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            map(cell);
            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return smallest;
    }

    [Fact]
    public void AListMemberFromAStructSequenceAllocatesWhatTheListAndItsElementsNeedAndNothingElse()
    {
        Cell cell = Record(("numbers", Ints(1, 2, 3)));

        Func<Cell, Order> engine = new LeanSource(structs: true).For<Order>();

        Assert.Equal([1, 2, 3], engine(cell).Numbers);

        long byHand = Allocated(ByHand, cell);
        long mapped = Allocated(engine, cell);

        Assert.Equal(byHand, mapped);
    }

    [Fact]
    public void TheInterfaceFormCostsMoreThanTheStructFormDoes()
    {
        Cell cell = Record(("numbers", Ints(1, 2, 3)));

        long structs = Allocated(new LeanSource(structs: true).For<Order>(), cell);
        long interfaces = Allocated(new LeanSource(structs: false).For<Order>(), cell);

        Assert.True(interfaces > structs, $"{interfaces} bytes through the interface, {structs} through the struct");
    }
#endif
}
