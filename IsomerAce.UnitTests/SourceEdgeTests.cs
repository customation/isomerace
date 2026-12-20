namespace IsomerAce.UnitTests;

/// <summary>
/// What a source's method does at the edges: an item that is null, a read or a
/// conversion that gives a null reference, and methods that refer to each other
/// when one of them cannot be made.
/// </summary>
public sealed class SourceEdgeTests
{
    private sealed class Cell
    {
        public string Name { get; set; } = "unnamed";

        public int Count { get; set; } = 3;

        public string Text { get; set; } = "t";
    }

    private sealed class Bag
    {
        public List<Cell> Items { get; set; } = [];
    }

    private sealed class Outer
    {
        public Inner? Inner { get; set; }

        public IDisposable? Content { get; set; }
    }

    private sealed class Inner
    {
        public Outer? Outer { get; set; }
    }

    /// <summary>Two values by position, each one character wide; a conversion to int.</summary>
    private sealed class NamedSource : Source<string>
    {
        public NamedSource()
        {
            Convert<string, int>(static text => int.Parse(text));
        }

        protected override IReadOnlyList<string>? Names => ["A", "B"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            int index = names[0] == "A" ? 0 : names[0] == "B" ? 1 : -1;

            return index < 0 ? null : Of(static (line, at) => line.Substring(at, 1), index, $"Position {index}");
        }
    }

    /// <summary>The item is every value; a conversion to int, as for a scalar target.</summary>
    private sealed class ItemSource : Source<string>
    {
        public ItemSource()
        {
            Convert<string, int>(static text => int.Parse(text));
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, $"Value '{names[0]}'");
    }

    /// <summary>The line's length, which becomes text; nothing for an empty line.</summary>
    private sealed class LengthSource : Source<string>
    {
        public LengthSource()
        {
            Convert<int, string>(static length => length == 0 ? null! : length.ToString());
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line.Length, "The length");
    }

    /// <summary>A value that is there, and null; and another way to read it as an int.</summary>
    private sealed class NullTryingSource : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => names[0] switch
            {
                "Count" => Try<string>(NothingButThere, "The value").Or<int>(static line => 7),
                "Text" => Try<string>(NothingButThere, "The value"),
                _ => null,
            };

        private static bool NothingButThere(string line, out string value)
        {
            value = null!;
            return true;
        }
    }

    /// <summary>One value, whose name is any; it is the line.</summary>
    private sealed class AnyNameSource : Source<string>
    {
        protected override IReadOnlyList<string>? Names => ["A"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, "The line");
    }

    private sealed class EchoSource : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, "The line");
    }

    [Fact]
    public void ANullItemGivesTheDefaultOfAScalarWhereTheSourceHasNames()
    {
        NamedSource source = new();

        Assert.Equal(0, Mapper<int>.Map(source.Item(null!)));
        Assert.Equal(0, source.For<int>()(null!));
        Assert.Equal(0, Mapper<(int, int)>.Map(source.Item(null!)).Item1);
        Assert.Equal(5, Mapper<int>.Map(source.Item("57")));
    }

    [Fact]
    public void ANullItemGivesTheDefaultOfAScalarThatTheSourceConverts()
    {
        ItemSource source = new();

        Assert.Equal(0, Mapper<int>.Map(source.Item(null!)));
        Assert.Equal(12, Mapper<int>.Map(source.Item("12")));
    }

    [Fact]
    public void AConversionThatGivesNullLeavesTheMemberAsTheConstructorMadeIt()
    {
        LengthSource source = new();

        Assert.Equal("unnamed", Mapper<Cell>.Map(source.Item("")).Name);
        Assert.Equal("3", Mapper<Cell>.Map(source.Item("abc")).Name);
    }

    [Fact]
    public void ATryThatGivesNullIsMissingWhicheverWayTheMemberWantsIt()
    {
        NullTryingSource source = new();

        Cell cell = Mapper<Cell>.Map(source.Item("x"));

        Assert.Equal(3, cell.Count);
        Assert.Equal("t", cell.Text);
    }

    [Fact]
    public void AMethodThatRefersToOneThatCouldNotBeMadeIsNotKept()
    {
        EchoSource source = new();

        InvalidOperationException first = Assert.Throws<InvalidOperationException>(() => source.For<Outer>());
        InvalidOperationException second = Assert.Throws<InvalidOperationException>(() => source.For<Inner>());

        Assert.Equal("System.IDisposable cannot be built: it is abstract.", first.Message);
        Assert.Equal(first.Message, second.Message);
    }

    [Fact]
    public void ACollectionIsNotBuiltFromTheItemWhereTheSourceHasNames()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new AnyNameSource().For<Bag>());

        Assert.Contains("Bag.Items", error.Message, StringComparison.Ordinal);
        Assert.Contains("has no usable source", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnItemOrItemsMadeWithoutASourceSaySo()
    {
        Assert.Equal(
            "This SourceItem holds no source. Make one with source.Item(item).",
            Assert.Throws<InvalidOperationException>(() => Mapper<Cell>.Map(default(SourceItem<string>))).Message);
        Assert.Equal(
            "This SourceItems holds no source. Make one with source.Items(items).",
            Assert.Throws<InvalidOperationException>(() => Mapper<Cell>.MapAll(default(SourceItems<string>))).Message);
        Assert.Equal(
            "This SourceItems holds no source. Make one with source.Items(items).",
            Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(default(SourceItems<string>), Json.Json.ToText())).Message);
    }
}
