using System.Reflection;

namespace IsomerAce.UnitTests;

/// <summary>
/// What a null item, an item handed on, a failing sequence and a member that a
/// constructor parameter stands for do when a source of struct items reads a member
/// of a target.
/// </summary>
public sealed class SourceItemMemberTests
{
    private static Cell Record(params (string Name, Cell Value)[] members) => Cell.Record(members);

    private static Cell Bump(Cell cell) => cell.WithVersion(cell.Version + 100);

    private struct Point
    {
        public int X { get; set; }
    }

    private sealed class Scalars
    {
        public string? Text { get; set; } = "kept";

        public int? Number { get; set; } = 7;

        public Point? Point { get; set; }

        public List<int>? Numbers { get; set; }

        public object? Any { get; set; }
    }

    private sealed record Number(int? Value);

    private sealed record NumberOr4(int? Value = 4);

    private sealed record Words(string? Text);

    private sealed class Likes
    {
        public List<ICellLike>? Items { get; set; }

        public IEnumerable<Cell>? Sequence { get; set; }

        public IReadOnlyList<Cell>? Listed { get; set; }

        public List<Cell>? Cells { get; set; }
    }

    private sealed class Arrays
    {
        public int[]? Array { get; set; }

        public List<int>? List { get; set; }

        public HashSet<int>? Set { get; set; }

        public IEnumerable<int>? Sequence { get; set; }
    }

    private sealed class ConvertingCellSource : CellSource
    {
        public ConvertingCellSource(bool toItem = true, bool toInterface = true)
        {
            if (toItem)
            {
                Convert<Cell, Cell>(Bump);
            }

            if (toInterface)
            {
                Convert<Cell, ICellLike>(static cell => new Converted(cell.Version + 1000));
            }
        }
    }

    /// <summary>A source whose sequence of cells is an iterator that fails on the cell that says so.</summary>
    private sealed class FailingSequenceSource : Source<Cell>
    {
        public FailingSequenceSource()
        {
            Convert<Cell, int>(static cell => checked((int)(long)cell.Payload!));
            Convert<Cell, IEnumerable<Cell>>(static cell => Sequence(cell));
        }

        public override bool PrefixedValues => false;

        protected override Exception Failed(Exception error, string what) => new CellException($"cell: {what}: {error.Message}", error);

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => Try<string, Cell>(Member, names[0], $"Property '{names[0]}'");

        private static bool Member(Cell item, string name, out Cell value)
        {
            foreach ((string key, Cell member) in ((string Name, Cell Value)[])item.Payload!)
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = member;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private static IEnumerable<Cell> Sequence(Cell cell)
        {
            Cell[] items = (Cell[])cell.Payload!;

            for (int i = 0; i < items.Length; i++)
            {
                if (items[i].Kind == CellKind.Text)
                {
                    throw new IOException($"enumerator failed at {i}");
                }

                yield return items[i];
            }
        }
    }

    // ---- a null item is no value where the member can hold a null

    [Fact]
    public void ANullItemGivesNoStringAndLeavesTheMemberAsItWas()
    {
        Scalars result = Mapper<Scalars>.Map(new CellSource().Item(Record(("text", Cell.Null))));

        Assert.Equal("kept", result.Text);
    }

    [Fact]
    public void ANullItemGivesNoNullableNumberAndLeavesTheMemberAsItWas()
    {
        Scalars result = Mapper<Scalars>.Map(new CellSource().Item(Record(("number", Cell.Null))));

        Assert.Equal(7, result.Number);
    }

    [Fact]
    public void ANullItemGivesNoObjectAndNoList()
    {
        Scalars result = Mapper<Scalars>.Map(new CellSource().Item(Record(("any", Cell.Null), ("numbers", Cell.Null))));

        Assert.Null(result.Any);
        Assert.Null(result.Numbers);
    }

    [Fact]
    public void ANullItemWhereANumberIsWantedIsReadAsAnyOtherAndFailsWithTheSourcesOwnMessage()
    {
        Exception error = Assert.ThrowsAny<Exception>(() => Mapper<Counter>.Map(new CellSource().Item(Record(("size", Cell.Null)))));

        Assert.Contains("A number is wanted, and this is a Null.", error.Message, StringComparison.Ordinal);
    }

    private sealed class Counter
    {
        public int Size { get; set; }
    }

    [Fact]
    public void ANullItemFillsANullableConstructorParameterWithItsDefault()
    {
        Assert.Null(Mapper<Number>.Map(new CellSource().Item(Record(("value", Cell.Null)))).Value);
        Assert.Null(Mapper<Words>.Map(new CellSource().Item(Record(("text", Cell.Null)))).Text);
    }

    [Fact]
    public void ANullItemLeavesAConstructorParameterWithADeclaredDefaultItsDefault()
    {
        Assert.Equal(4, Mapper<NumberOr4>.Map(new CellSource().Item(Record(("value", Cell.Null)))).Value);
    }

    [Fact]
    public void ANullItemWhereANullableStructIsWantedIsNoValueWhetherOrNotTheSourceRefusesItems()
    {
        Scalars lenient = Mapper<Scalars>.Map(new PlainCellSourceWithNull().Item(Record(("point", Cell.Null))));
        Scalars strict = Mapper<Scalars>.Map(new CellSource().Item(Record(("point", Cell.Null))));

        Assert.Null(lenient.Point);
        Assert.Null(strict.Point);
    }

    /// <summary>Says which cell is null and nothing else.</summary>
    private sealed class PlainCellSourceWithNull : PlainCellSource
    {
        protected override bool IsNull(Cell item) => item.Kind == CellKind.Null;
    }

    [Fact]
    public void ANullableStructIsStillBuiltFromARecord()
    {
        Scalars result = Mapper<Scalars>.Map(new CellSource().Item(Record(("point", Record(("x", Cell.Number(3)))))));

        Assert.Equal(3, result.Point!.Value.X);
    }

    [Fact]
    public void AnItemThatIsNotNullIsReadAsBefore()
    {
        Scalars result = Mapper<Scalars>.Map(new CellSource().Item(Record(("text", Cell.Text("t")), ("number", Cell.Number(2)))));

        Assert.Equal("t", result.Text);
        Assert.Equal(2, result.Number);
    }

    // ---- a collection of an interface the item implements

    [Fact]
    public void AListOfAnInterfaceGetsTheConversionToIt()
    {
        Likes result = Mapper<Likes>.Map(new ConvertingCellSource().Item(Record(("items", Cell.List(Cell.Number(5), Cell.Number(6))))));

        Assert.All(result.Items!, item => Assert.IsType<Converted>(item));
        Assert.Equal([1000, 1000], result.Items!.Select(item => item.Version));
    }

    [Fact]
    public void AListOfAnInterfaceHoldsTheItemsAsTheyAreWithoutAConversionToIt()
    {
        Likes result = Mapper<Likes>.Map(new ConvertingCellSource(toInterface: false).Item(Record(("items", Cell.List(Cell.Number(5))))));

        Cell item = Assert.IsType<Cell>(Assert.Single(result.Items!));
        Assert.Equal(CellKind.Number, item.Kind);
    }

    [Fact]
    public void ARootThatIsAnInterfaceTheItemImplementsIsTheItemOrItsConversion()
    {
        Assert.IsType<Cell>(Mapper<ICellLike>.Map(new CellSource().Item(Cell.Number(1))));
        Assert.IsType<Converted>(Mapper<ICellLike>.Map(new ConvertingCellSource().Item(Cell.Number(1))));
    }

    // ---- the elements of a sequence of the source's own items

    [Fact]
    public void AnEnumerableMemberOfTheItemTypeGetsTheExactConversionOfItsElements()
    {
        Cell items = Cell.List(Cell.Number(1), Cell.Number(2));

        Likes result = Mapper<Likes>.Map(new ConvertingCellSource().Item(Record(("sequence", items), ("listed", items), ("cells", items))));

        Assert.Equal([100, 100], result.Sequence!.Select(cell => cell.Version));
        Assert.Equal([100, 100], result.Listed!.Select(cell => cell.Version));
        Assert.Equal([100, 100], result.Cells!.Select(cell => cell.Version));
    }

    [Fact]
    public void AnEnumerableMemberOfTheItemTypeIsTheSourcesSequenceWithoutSuchAConversion()
    {
        Cell items = Cell.List(Cell.Number(1), Cell.Number(2));

        Likes result = Mapper<Likes>.Map(new ConvertingCellSource(toItem: false).Item(Record(("sequence", items))));

        Assert.Equal([0, 0], result.Sequence!.Select(cell => cell.Version));
    }

    // ---- the item as the root

    [Fact]
    public void AnItemMappedToItsOwnStructTypeIsTheItemAsItIs()
    {
        Cell result = Mapper<Cell>.Map(new PlainCellSource().Item(Cell.Number(5)));

        Assert.Equal(CellKind.Number, result.Kind);
        Assert.Equal(5L, result.Payload);
    }

    [Fact]
    public void AnItemMappedToItsOwnStructTypeIsConvertedByTheExactConversion()
    {
        Cell result = Mapper<Cell>.Map(new ConvertingCellSource().Item(Cell.Number(5)));

        Assert.Equal(CellKind.Number, result.Kind);
        Assert.Equal(100, result.Version);
    }

    [Fact]
    public void ManyItemsMappedToTheirOwnStructTypeAreEachConvertedToo()
    {
        List<Cell> plain = Mapper<Cell>.MapAll(new PlainCellSource().Items([Cell.Number(1), Cell.Text("t")]));
        List<Cell> converted = Mapper<Cell>.MapAll(new ConvertingCellSource().Items([Cell.Number(1), Cell.Text("t")]));

        Assert.Equal([CellKind.Number, CellKind.Text], plain.Select(cell => cell.Kind));
        Assert.Equal([100, 100], converted.Select(cell => cell.Version));
    }

    // ---- a failing sequence is named by the place of the element, whatever it is built into

    [Fact]
    public void ASequenceThatFailsWhileItIsReadNamesTheElementForAnArrayAsForAListAndASet()
    {
        Cell items = Cell.List(Cell.Number(1), Cell.Text("boom"), Cell.Number(3));
        FailingSequenceSource source = new();

        foreach (string member in new[] { "array", "list", "set", "sequence" })
        {
            CellException error = Assert.Throws<CellException>(() => Mapper<Arrays>.Map(source.Item(Record((member, items)))));
            InvalidOperationException inner = Assert.IsType<InvalidOperationException>(error.InnerException);

            Assert.Contains("The element at index 1 could not be read as Int32: enumerator failed at 1", error.Message, StringComparison.Ordinal);
            Assert.IsType<IOException>(inner.InnerException);
        }
    }

    // ---- a property that only a constructor parameter sets

    [AttributeUsage(AttributeTargets.Property)]
    private sealed class WireAttribute(string name) : Attribute
    {
        public string Name => name;
    }

    [AttributeUsage(AttributeTargets.Property)]
    private sealed class HiddenAttribute : Attribute;

    private sealed class ReadOnlyThing
    {
        public ReadOnlyThing(string name, int count = 4)
        {
            Name = name;
            Count = count;
        }

        [Wire("title")]
        public string Name { get; }

        [Hidden]
        public int Count { get; }
    }

    private sealed class WireBag : Source<Dictionary<string, string>>
    {
        public List<string> Asked { get; } = [];

        protected override bool Includes(MemberInfo member)
        {
            Asked.Add($"Includes {member.Name}");
            return !member.IsDefined(typeof(HiddenAttribute));
        }

        protected override IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names)
        {
            Asked.Add($"NamesOf {member.Name}");
            return member.GetCustomAttribute<WireAttribute>() is { } wire ? [wire.Name] : names;
        }

        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> names)
            => Try<string, string>(static (Dictionary<string, string> item, string key, out string value) => item.TryGetValue(key, out value!), names[0], $"Field '{names[0]}'");
    }

    [Fact]
    public void AGetOnlyPropertyThatAConstructorParameterStandsForIsReadUnderTheNameTheSourceGives()
    {
        WireBag source = new();
        Dictionary<string, string> item = new(StringComparer.OrdinalIgnoreCase) { ["title"] = "T", ["name"] = "wrong" };

        ReadOnlyThing result = Mapper<ReadOnlyThing>.Map(source.Item(item));

        Assert.Equal("T", result.Name);
    }

    [Fact]
    public void AGetOnlyPropertyTheSourceLeavesOutIsMissingForItsConstructorParameter()
    {
        WireBag source = new();
        Dictionary<string, string> item = new(StringComparer.OrdinalIgnoreCase) { ["title"] = "T", ["count"] = "9" };

        ReadOnlyThing result = Mapper<ReadOnlyThing>.Map(source.Item(item));

        Assert.Equal(4, result.Count);
        Assert.Contains("Includes Count", source.Asked);
        Assert.Contains("Includes Name", source.Asked);
    }

    [Fact]
    public void ASourceThatSaysNothingAboutMembersIsNotAskedAndSeesTheEnginesNames()
    {
        PlainBag source = new();
        Dictionary<string, string> item = new(StringComparer.OrdinalIgnoreCase) { ["title"] = "T", ["name"] = "N", ["count"] = "9" };

        ReadOnlyThing result = Mapper<ReadOnlyThing>.Map(source.Item(item));

        Assert.Equal("N", result.Name);
        Assert.Equal(9, result.Count);
    }

    private sealed class PlainBag : Source<Dictionary<string, string>>
    {
        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> names)
            => Try<string, string>(static (Dictionary<string, string> item, string key, out string value) => item.TryGetValue(key, out value!), names[0], $"Field '{names[0]}'");
    }
}
