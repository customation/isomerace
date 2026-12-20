namespace IsomerAce.UnitTests;

/// <summary>
/// An item written through a target is asked whether the source calls it null, as an item that is read is, where
/// the source overrides <c>IsNull</c>: it is then written as a null reference is.
/// </summary>
public sealed class SourceItemWriteNullTests
{
    private static readonly string[] Columns = ["Name", "City"];

    /// <summary>A source of cells listing two text values; a record is read by name.</summary>
    private class NamedCells : Source<Cell>
    {
        public override string Description => "the record's members";

        protected override IReadOnlyList<string>? Names => Columns;

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => Of<string, string?>(Text, names[0], names[0]);

        private static string? Text(Cell item, string name)
        {
            if (item.Kind == CellKind.Record)
            {
                foreach ((string key, Cell member) in ((string Name, Cell Value)[])item.Payload!)
                {
                    if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return (string)member.Payload!;
                    }
                }
            }

            return null;
        }
    }

    /// <summary>The same source, which says that a null cell is null.</summary>
    private sealed class NullAwareCells : NamedCells
    {
        public int Asked { get; private set; }

        protected override bool IsNull(Cell item)
        {
            Asked++;
            return item.Kind == CellKind.Null;
        }
    }

    /// <summary>An item that is a class, with a sentinel that stands for nothing.</summary>
    private sealed class Line(string text)
    {
        public static readonly Line Nothing = new("-");

        public string Text => text;
    }

    private sealed class NullAwareLines : Source<Line>
    {
        public int Asked { get; private set; }

        protected override IReadOnlyList<string>? Names => ["Text"];

        protected override SourceValue<Line>? Find(IReadOnlyList<string> names) => Of(static line => line.Text, "Text");

        protected override bool IsNull(Line item)
        {
            Asked++;
            return ReferenceEquals(item, Line.Nothing);
        }
    }

    private static readonly Cell Ada = Cell.Record(("name", Cell.Text("Ada")), ("city", Cell.Text("Oslo")));

    private static readonly Cell Bob = Cell.Record(("name", Cell.Text("Bob")), ("city", Cell.Text("Bergen")));

    [Fact]
    public void ANullItemOfASourceThatSaysWhatIsNullIsWrittenAsANullReferenceIs()
    {
        NullAwareCells source = new();
        JsonTarget target = new();

        Assert.Equal("{\"Name\":\"Ada\",\"City\":\"Oslo\"}", JsonTarget.Text(writer => Mapper.Write(source.Item(Ada), target.To(writer))));
        Assert.Equal("null", JsonTarget.Text(writer => Mapper.Write(source.Item(Cell.Null), target.To(writer))));
    }

    [Fact]
    public void ANullItemAmongTheItemsOfWriteAllIsANullElement()
    {
        NullAwareCells source = new();
        JsonTarget target = new();

        Assert.Equal(
            "[{\"Name\":\"Ada\",\"City\":\"Oslo\"},null,{\"Name\":\"Bob\",\"City\":\"Bergen\"}]",
            JsonTarget.Text(writer => Mapper.WriteAll(source.Items([Ada, Cell.Null, Bob]), target.To(writer))));
    }

    [Fact]
    public void TheMethodForALoopAsksForEachItem()
    {
        NullAwareCells source = new();
        JsonTarget target = new();
        Action<Cell, System.Text.Json.Utf8JsonWriter> write = source.For(target);

        Assert.Equal("null", JsonTarget.Text(writer => write(Cell.Null, writer)));
        Assert.Equal(1, source.Asked);

        JsonTarget.Text(writer => write(Ada, writer));
        Assert.Equal(2, source.Asked);
    }

    [Fact]
    public void WhereTheTargetLeavesOutTheNullPutNothingIsWrittenForANullItem()
    {
        NullAwareCells source = new();
        JsonTarget target = new(leaves: JsonLeaves.NullElement);

        Assert.Equal("[{\"Name\":\"Ada\",\"City\":\"Oslo\"}]", JsonTarget.Text(writer => Mapper.WriteAll(source.Items([Ada, Cell.Null]), target.To(writer))));
    }

    [Fact]
    public void ASourceThatDoesNotOverrideItWritesANullCellAsAnItemWithNothingInIt()
    {
        NamedCells source = new();
        JsonTarget target = new();

        Assert.Equal("{\"Name\":null,\"City\":null}", JsonTarget.Text(writer => Mapper.Write(source.Item(Cell.Null), target.To(writer))));
    }

    [Fact]
    public void ANullReferenceIsNullWithoutAskingTheSourceAndASentinelIsAskedAbout()
    {
        NullAwareLines source = new();
        JsonTarget target = new();

        Assert.Equal("null", JsonTarget.Text(writer => Mapper.Write(source.Item(null!), target.To(writer))));
        Assert.Equal(0, source.Asked);

        Assert.Equal("null", JsonTarget.Text(writer => Mapper.Write(source.Item(Line.Nothing), target.To(writer))));
        Assert.Equal("{\"Text\":\"hi\"}", JsonTarget.Text(writer => Mapper.Write(source.Item(new Line("hi")), target.To(writer))));
        Assert.Equal(2, source.Asked);
    }

    [Fact]
    public void ASentinelAmongTheItemsOfWriteAllIsANullElement()
    {
        NullAwareLines source = new();
        JsonTarget target = new();

        Assert.Equal(
            "[{\"Text\":\"a\"},null,null]",
            JsonTarget.Text(writer => Mapper.WriteAll(source.Items([new Line("a"), Line.Nothing, null!]), target.To(writer))));
    }
}
