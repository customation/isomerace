using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source that converts an item to a sequence of entries gets dictionaries from the engine: each value made
/// by the source's own method for the value type, as an element of a collection is.
/// </summary>
public sealed class SourceItemDictionaryTests
{
    internal sealed class Bag
    {
        public Dictionary<string, int>? Counts { get; set; }

        public IDictionary<string, string>? Words { get; set; }

        public IReadOnlyDictionary<string, int>? Fixed { get; set; }

        public Dictionary<string, int?>? Maybe { get; set; }

        public Dictionary<string, CellNode?>? Nodes { get; set; }

        public Dictionary<string, List<int>>? Lists { get; set; }

        public Dictionary<string, Dictionary<string, int>>? Nested { get; set; }

        public Dictionary<string, Cell>? Raw { get; set; }

        public Dictionary<int, string>? ByIndex { get; set; }

        public List<Dictionary<string, int>>? Rows { get; set; }

        public Dictionary<string, int> Kept { get; set; } = new() { ["kept"] = 1 };
    }

    internal sealed class Tree
    {
        public string? Name { get; set; }

        public Dictionary<string, Tree>? Children { get; set; }
    }

    internal sealed class NotBuilt
    {
        public SortedDictionary<string, int>? Sorted { get; set; }
    }

    internal sealed class WrongKey
    {
        public Dictionary<long, int>? Counts { get; set; }
    }

    /// <summary>The entries of a record, the indexes of a list; a text says what to do with the sequence.</summary>
    private class EntrySource : CellSource
    {
        public EntrySource()
        {
            Convert<Cell, IEnumerable<KeyValuePair<string, Cell>>>(Entries);
            Convert<Cell, IEnumerable<KeyValuePair<int, Cell>>>(Indexed);
        }

        private static IEnumerable<KeyValuePair<string, Cell>> Entries(Cell cell)
        {
            if (cell.Kind == CellKind.Text)
            {
                switch ((string)cell.Payload!)
                {
                    case "none":
                        return null!;

                    case "boom":
                        return Broken(first: true);

                    case "bang":
                        return Broken(first: false);
                }
            }

            return CellReads.Entries(cell);
        }

        private static IEnumerable<KeyValuePair<string, Cell>> Broken(bool first)
        {
            if (first)
            {
                yield return new("a", Cell.Number(1));
            }

            throw new InvalidOperationException("broken");
        }

        private static IEnumerable<KeyValuePair<int, Cell>> Indexed(Cell cell)
        {
            Cell[] items = CellReads.Items(cell);

            for (int i = 0; i < items.Length; i++)
            {
                yield return new(i, items[i]);
            }
        }
    }

    private static Cell Record(params (string Name, Cell Value)[] members) => Cell.Record(members);

    private static Cell Numbers(params (string Name, long Value)[] members) => Record([.. members.Select(member => (member.Name, Cell.Number(member.Value)))]);

    private static Bag Read(Cell item, EntrySource? source = null) => Mapper<Bag>.Map((source ?? new EntrySource()).Item(item))!;

    // ---- the dictionary types

    [Fact]
    public void ADictionaryIsMadeFromTheEntriesOfTheItem()
    {
        Bag bag = Read(Record(("counts", Numbers(("a", 1), ("b", 2)))));

        Assert.Equal(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, bag.Counts);
    }

    [Fact]
    public void AnIDictionaryAndAnIReadOnlyDictionaryAreMadeToo()
    {
        Bag bag = Read(Record(
            ("words", Record(("x", Cell.Text("one")), ("y", Cell.Text("two")))),
            ("fixed", Numbers(("a", 1)))));

        Assert.IsType<Dictionary<string, string>>(bag.Words);
        Assert.Equal("two", bag.Words!["y"]);
        Assert.IsType<Dictionary<string, int>>(bag.Fixed);
        Assert.Equal(1, bag.Fixed!["a"]);
    }

    [Fact]
    public void ADictionaryAsTheRootIsMadeToo()
    {
        EntrySource source = new();
        Cell item = Numbers(("a", 1), ("b", 2));

        Assert.Equal(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, Mapper<Dictionary<string, int>>.Map(source.Item(item)));
        Assert.Equal(2, Mapper<IDictionary<string, int>>.Map(source.Item(item))!["b"]);
        Assert.Equal(2, Mapper<IReadOnlyDictionary<string, int>>.Map(source.Item(item))!["b"]);
        Assert.Null(Mapper<Dictionary<string, int>>.Map(source.Item(Cell.Null)));
        Assert.Equal([2], Mapper<Dictionary<string, int>>.MapAll(source.Items([item, Numbers(("a", 1), ("b", 2))])).Select(dictionary => dictionary.Count).Distinct());
    }

    [Fact]
    public void ADictionaryIsMadeAsAnElementOfAList()
    {
        Bag bag = Read(Record(("rows", Cell.List(Numbers(("a", 1)), Numbers(("b", 2), ("c", 3))))));

        Assert.Equal(2, bag.Rows!.Count);
        Assert.Equal(1, bag.Rows[0]["a"]);
        Assert.Equal(3, bag.Rows[1]["c"]);
    }

    // ---- the values

    [Fact]
    public void ValuesAreNumbersStringsNullablesListsAndDictionaries()
    {
        Bag bag = Read(Record(
            ("maybe", Record(("a", Cell.Number(1)), ("b", Cell.Null))),
            ("lists", Record(("x", Cell.List(Cell.Number(1), Cell.Number(2))), ("y", Cell.List()))),
            ("nested", Record(("p", Numbers(("a", 1))), ("q", Numbers(("b", 2), ("c", 3)))))));

        Assert.Equal(1, bag.Maybe!["a"]);
        Assert.Null(bag.Maybe["b"]);
        Assert.Equal([1, 2], bag.Lists!["x"]);
        Assert.Empty(bag.Lists["y"]);
        Assert.Equal(1, bag.Nested!["p"]["a"]);
        Assert.Equal(3, bag.Nested["q"]["c"]);
    }

    [Fact]
    public void ValuesAreObjectsEachMadeByTheMethodForTheirType()
    {
        Bag bag = Read(Record(("nodes", Record(
            ("n1", Record(("name", Cell.Text("one")), ("size", Cell.Number(1)))),
            ("n2", Record(("name", Cell.Text("two")), ("size", Cell.Number(2))))))));

        Assert.Equal("one", bag.Nodes!["n1"]!.Name);
        Assert.Equal(2, bag.Nodes["n2"]!.Size);
    }

    [Fact]
    public void AnObjectValueThatIsNullIsNull()
    {
        Bag bag = Read(Record(("nodes", Record(("n1", Cell.Null)))));

        Assert.True(bag.Nodes!.ContainsKey("n1"));
        Assert.Null(bag.Nodes["n1"]);
    }

    [Fact]
    public void AValueThatIsTheItemTypeIsTheItemAsItIs()
    {
        Cell inner = Record(("k", Cell.Number(1)));

        Bag bag = Read(Record(("raw", Record(("a", Cell.Number(7)), ("b", inner)))));

        Assert.Equal(7L, bag.Raw!["a"].Payload);
        Assert.Equal(CellKind.Record, bag.Raw["b"].Kind);
        Assert.Equal(0, bag.Raw["a"].Version);
    }

    private sealed class BumpingSource : EntrySource
    {
        public BumpingSource() => Convert<Cell, Cell>(static cell => cell.WithVersion(cell.Version + 100));
    }

    [Fact]
    public void AValueThatIsTheItemTypeGoesThroughTheSourcesConversionOfAnItemToAnItem()
    {
        Bag bag = Read(Record(("raw", Record(("a", Cell.Number(7))))), new BumpingSource());

        Assert.Equal(100, bag.Raw!["a"].Version);
    }

    [Fact]
    public void AKeyThatIsNotAStringIsTheKeyOfTheSequence()
    {
        Bag bag = Read(Record(("byIndex", Cell.List(Cell.Text("x"), Cell.Text("y"), Cell.Text("z")))));

        Assert.Equal(new Dictionary<int, string> { [0] = "x", [1] = "y", [2] = "z" }, bag.ByIndex);
    }

    [Fact]
    public void ADictionaryOfADeeperTypeThatContainsItselfIsMade()
    {
        Tree tree = Mapper<Tree>.Map(new EntrySource().Item(Record(
            ("name", Cell.Text("root")),
            ("children", Record(
                ("a", Record(("name", Cell.Text("a")), ("children", Record(("c", Record(("name", Cell.Text("c")))))))),
                ("b", Record(("name", Cell.Text("b")))))))))!;

        Assert.Equal("root", tree.Name);
        Assert.Equal("a", tree.Children!["a"].Name);
        Assert.Equal("c", tree.Children["a"].Children!["c"].Name);
        Assert.Null(tree.Children["b"].Children);
    }

    // ---- keys, nulls and the missing

    [Fact]
    public void AKeyThatComesTwiceKeepsTheLaterEntry()
    {
        Bag bag = Read(Record(("counts", Record(("a", Cell.Number(1)), ("b", Cell.Number(5)), ("a", Cell.Number(2))))));

        Assert.Equal(2, bag.Counts!.Count);
        Assert.Equal(2, bag.Counts["a"]);
    }

    [Fact]
    public void ANullSequenceIsAMissingValue()
    {
        Bag bag = Read(Record(("kept", Cell.Text("none"))));

        Assert.Equal(new Dictionary<string, int> { ["kept"] = 1 }, bag.Kept);
    }

    [Fact]
    public void ANullItemIsAMissingValueForAMemberThatCanHoldANull()
    {
        Bag bag = Read(Record(("counts", Cell.Null)));

        Assert.Null(bag.Counts);
    }

    [Fact]
    public void ANullValueWhereTheValueTypeHasNoNullFailsAndNamesTheEntry()
    {
        DataException failure = Assert.Throws<DataException>(
            () => Read(Record(("counts", Record(("a", Cell.Number(1)), ("b", Cell.Null))))));

        Assert.Contains("Property 'counts' could not be read into Bag.Counts", failure.Message);
        Assert.Contains("The entry 'b' could not be read as Int32: A number is wanted, and this is a Null.", failure.Message);
        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.IsType<FormatException>(failure.InnerException!.InnerException);
    }

    [Fact]
    public void AValueThatFailsIsNamedByItsKey()
    {
        DataException failure = Assert.Throws<DataException>(
            () => Read(Record(("words", Record(("x", Cell.Text("one")), ("y", Cell.Number(2)))))));

        Assert.Contains("The entry 'y' could not be read as String: A text is wanted, and this is a Number.", failure.Message);
    }

    [Fact]
    public void AnObjectValueTheSourceRefusesIsNamedByItsKey()
    {
        DataException failure = Assert.Throws<DataException>(
            () => Read(Record(("nodes", Record(("n1", Record(("name", Cell.Text("one")))), ("n2", Cell.Number(1)))))));

        Assert.Contains("Property 'nodes' could not be read into Bag.Nodes", failure.Message);
        Assert.Contains("The entry 'n2' could not be read as CellNode: A record is wanted, and this is a Number.", failure.Message);
    }

    [Fact]
    public void AFailureTheSourceHasReportedAlreadyPassesAsItIs()
    {
        DataException failure = Assert.Throws<DataException>(
            () => Read(Record(("nodes", Record(("n1", Record(("size", Cell.Text("big")))))))));

        Assert.Contains("CellNode.Size", failure.Message);
        Assert.DoesNotContain("The entry", failure.Message);
    }

    [Fact]
    public void AFailureWhileTheSequenceIsReadIsNamedByTheKeyLastRead()
    {
        DataException after = Assert.Throws<DataException>(() => Read(Record(("counts", Cell.Text("boom")))));
        DataException first = Assert.Throws<DataException>(() => Read(Record(("counts", Cell.Text("bang")))));

        Assert.Contains("The entry 'a' could not be read as Int32: broken", after.Message);
        Assert.Contains("The entries could not be read: broken", first.Message);
    }

    [Fact]
    public void AnItemThatIsNoSequenceOfEntriesFailsWithTheConversionsOwnWords()
    {
        DataException failure = Assert.Throws<DataException>(() => Read(Record(("counts", Cell.Number(1)))));

        Assert.Contains("A record is wanted, and this is a Number.", failure.Message);
    }

    // ---- what is not built, and what comes first

    [Fact]
    public void ADictionaryTypeThatIsNotBuiltIsLeftToTheRulesAfterIt()
    {
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => Mapper<NotBuilt>.Map(new EntrySource().Item(Record())));

        Assert.Contains("SortedDictionary", failure.Message);
    }

    [Fact]
    public void AKeyTypeThatDiffersFromTheSequencesIsNotBuilt()
    {
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => Mapper<WrongKey>.Map(new EntrySource().Item(Record())));

        Assert.Contains("Dictionary", failure.Message);
    }

    private sealed class ExactSource : EntrySource
    {
        public ExactSource() => Convert<Cell, Dictionary<string, int>>(static _ => new Dictionary<string, int> { ["own"] = 1 });
    }

    [Fact]
    public void AnExactConversionToTheDictionaryTypeComesBeforeTheEntries()
    {
        Bag bag = Read(Record(("counts", Numbers(("a", 1)))), new ExactSource());

        Assert.Equal(new Dictionary<string, int> { ["own"] = 1 }, bag.Counts);
    }

    private sealed class OpenSource : EntrySource
    {
        private static readonly Func<Cell, Dictionary<string, int>> Own = static _ => new Dictionary<string, int> { ["open"] = 2 };

        public OpenSource() => Convert<Cell>(static wanted => wanted == typeof(Dictionary<string, int>) ? Own : null);
    }

    [Fact]
    public void AnOpenConversionToTheDictionaryTypeComesBeforeTheEntries()
    {
        Bag bag = Read(Record(("counts", Numbers(("a", 1)))), new OpenSource());

        Assert.Equal(new Dictionary<string, int> { ["open"] = 2 }, bag.Counts);
    }

    [Fact]
    public void AValueThatIsADictionaryAlreadyIsTheValueAsItIs()
    {
        DirectSource source = new();

        Bag bag = Mapper<Bag>.Map(source.Item(Cell.Null))!;

        Assert.Same(DirectSource.Given, bag.Counts);
    }

    /// <summary>A source whose value for a member is a dictionary of entries of its own.</summary>
    private sealed class DirectSource : Source<Cell>
    {
        public static readonly Dictionary<string, int> Given = new() { ["g"] = 9 };

        public override bool PrefixedValues => false;

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => names[0] == "Counts" ? Of<Dictionary<string, int>>(static _ => Given, "Counts") : null;
    }

    [Fact]
    public void AValueThatIsASequenceOfEntriesAlreadyIsEnumerated()
    {
        EntriesSource source = new();

        Bag bag = Mapper<Bag>.Map(source.Item(Cell.Null))!;

        Assert.Equal(new Dictionary<string, int> { ["a"] = 4, ["b"] = 5 }, bag.Counts);
    }

    /// <summary>A source whose value for a member is a list of entries whose values are cells.</summary>
    private sealed class EntriesSource : Source<Cell>
    {
        public EntriesSource() => Convert<Cell, int>(static cell => checked((int)(long)cell.Payload!));

        public override bool PrefixedValues => false;

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => names[0] == "Counts"
                ? Of<List<KeyValuePair<string, Cell>>>(static _ => [new("a", Cell.Number(4)), new("b", Cell.Number(5))], "Counts")
                : null;
    }
}
