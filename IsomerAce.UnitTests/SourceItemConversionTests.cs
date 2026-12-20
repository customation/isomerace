using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// An exact conversion of the source's own item type comes before "the value as
/// it is", and a collection names the element that fails by its place.
/// </summary>
public sealed class SourceItemConversionTests
{
    private static Cell Record(params (string Name, Cell Value)[] members) => Cell.Record(members);

    /// <summary>What a conversion of a cell to a cell does: counts one more hundred.</summary>
    private static Cell Bump(Cell cell) => cell.WithVersion(cell.Version + 100);

    private sealed class Wrapper
    {
        public Cell Value { get; set; }

        public List<Cell> Cells { get; set; } = [];

        public Cell[] CellArray { get; set; } = [];

        public object? Any { get; set; }

        public ICellLike? Like { get; set; }

        public List<object?> Anys { get; set; } = [];
    }

    /// <summary>A source that converts a cell to a cell, to <see cref="object"/> and to an interface.</summary>
    private sealed class ConvertingCellSource : PlainCellSource
    {
        public ConvertingCellSource()
        {
            Convert<Cell, Cell>(Bump);
            Convert<Cell, object>(static cell => $"object {cell.Version}");
            Convert<Cell, ICellLike>(static cell => new Converted(cell.Version + 1000));
        }
    }

    private static Cell Item(params (string Name, Cell Value)[] members) => Record(members);

    // ---- an exact conversion comes first

    [Fact]
    public void AnExactConversionOfTheItemToItselfIsAppliedToAMemberOfTheItemType()
    {
        Wrapper result = Mapper<Wrapper>.Map(new ConvertingCellSource().Item(Item(("value", Cell.Number(1)))));

        Assert.Equal(100, result.Value.Version);
        Assert.Equal(CellKind.Number, result.Value.Kind);
    }

    [Fact]
    public void WithoutSuchAConversionTheMemberGetsTheValueAsItIs()
    {
        Wrapper result = Mapper<Wrapper>.Map(new PlainCellSource().Item(Item(("value", Cell.Number(1)))));

        Assert.Equal(0, result.Value.Version);
        Assert.Equal(CellKind.Number, result.Value.Kind);
    }

    [Fact]
    public void AnExactConversionOfTheItemToItselfIsAppliedToTheElementsOfAListAndAnArray()
    {
        Cell items = Cell.List(Cell.Number(1), Cell.Text("t"));

        Wrapper result = Mapper<Wrapper>.Map(new ConvertingCellSource().Item(Item(("cells", items), ("cellArray", items))));

        Assert.Equal([100, 100], result.Cells.Select(cell => cell.Version));
        Assert.Equal([100, 100], result.CellArray.Select(cell => cell.Version));
        Assert.Equal([CellKind.Number, CellKind.Text], result.Cells.Select(cell => cell.Kind));
    }

    [Fact]
    public void WithoutSuchAConversionTheElementsAreHandedOnAsTheyAre()
    {
        Cell items = Cell.List(Cell.Number(1), Cell.Text("t"));

        Wrapper result = Mapper<Wrapper>.Map(new PlainCellSource().Item(Item(("cells", items), ("cellArray", items))));

        Assert.Equal([0, 0], result.Cells.Select(cell => cell.Version));
        Assert.Equal([0, 0], result.CellArray.Select(cell => cell.Version));
    }

    [Fact]
    public void AConversionToObjectIsAppliedWhereObjectIsWanted()
    {
        Wrapper result = Mapper<Wrapper>.Map(new ConvertingCellSource().Item(Item(("any", Cell.Number(1)), ("anys", Cell.List(Cell.Number(1), Cell.Text("t"))))));

        Assert.Equal("object 0", result.Any);
        Assert.Equal(["object 0", "object 0"], result.Anys);
    }

    [Fact]
    public void WithoutAConversionToObjectTheValueIsHandedOnAsItIs()
    {
        Wrapper result = Mapper<Wrapper>.Map(new PlainCellSource().Item(Item(("any", Cell.Number(1)), ("anys", Cell.List(Cell.Number(1))))));

        Assert.IsType<Cell>(result.Any);
        Assert.Equal(CellKind.Number, ((Cell)result.Any!).Kind);
        Assert.IsType<Cell>(Assert.Single(result.Anys));
    }

    [Fact]
    public void AConversionToAnInterfaceIsAppliedWhereThatInterfaceIsWanted()
    {
        Wrapper result = Mapper<Wrapper>.Map(new ConvertingCellSource().Item(Item(("like", Cell.Number(1)))));

        Assert.IsType<Converted>(result.Like);
        Assert.Equal(1000, result.Like!.Version);
    }

    [Fact]
    public void WithoutAConversionToTheInterfaceTheValueIsHandedOnAsItIs()
    {
        Wrapper result = Mapper<Wrapper>.Map(new PlainCellSource().Item(Item(("like", Cell.Number(1)))));

        Assert.IsType<Cell>(result.Like);
    }

    // ---- an element that fails is named by its place

    [Fact]
    public void AFailingElementOfAListIsNamedByItsPlace()
    {
        DataException error = Assert.Throws<DataException>(
            () => Mapper<CellCollections>.Map(new PlainCellSource().Item(Item(("numberList", Cell.List(Cell.Number(1), Cell.Number(2), Cell.Text("x")))))));

        Assert.Equal(
            "Property 'numberList' could not be read into CellCollections.NumberList (List`1): The element at index 2 could not be read as Int32: A number is wanted, and this is a Text.",
            error.Message);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.IsType<FormatException>(error.InnerException!.InnerException);
    }

    [Fact]
    public void AFailingElementOfAnArrayIsNamedByItsPlace()
    {
        DataException error = Assert.Throws<DataException>(
            () => Mapper<CellCollections>.Map(new PlainCellSource().Item(Item(("numberArray", Cell.List(Cell.Text("x"), Cell.Number(2)))))));

        Assert.Equal(
            "Property 'numberArray' could not be read into CellCollections.NumberArray (Int32[]): The element at index 0 could not be read as Int32: A number is wanted, and this is a Text.",
            error.Message);
    }

    [Fact]
    public void AFailingElementOfASetIsNamedByItsPlace()
    {
        DataException error = Assert.Throws<DataException>(
            () => Mapper<CellCollections>.Map(new PlainCellSource().Item(Item(("numberSet", Cell.List(Cell.Number(1), Cell.Text("x")))))));

        Assert.Equal(
            "Property 'numberSet' could not be read into CellCollections.NumberSet (HashSet`1): The element at index 1 could not be read as Int32: A number is wanted, and this is a Text.",
            error.Message);
    }

    [Fact]
    public void AFailingElementOfAListOfListsIsNamedAtEachLevel()
    {
        Cell rows = Cell.List(Cell.List(Cell.Number(1)), Cell.List(Cell.Text("x")));

        DataException error = Assert.Throws<DataException>(() => Mapper<CellCollections>.Map(new PlainCellSource().Item(Item(("rows", rows)))));

        Assert.Equal(
            "Property 'rows' could not be read into CellCollections.Rows (List`1): The element at index 1 could not be read as List`1: The element at index 0 could not be read as Int32: A number is wanted, and this is a Text.",
            error.Message);
    }

    [Fact]
    public void AFailureThatTheSourceHasReportedAlreadyIsNotWrappedAgain()
    {
        // The element's own method names the property that failed; the list does not add a place.
        Cell kids = Cell.List(Record(("size", Cell.Number(1))), Record(("size", Cell.Text("x"))));

        DataException error = Assert.Throws<DataException>(() => Mapper<CellNode>.Map(new PlainCellSource().Item(Record(("kids", kids)))));

        Assert.Equal("Property 'size' could not be read into CellNode.Size (Int32): A number is wanted, and this is a Text.", error.Message);
        Assert.DoesNotContain("The element at index", error.Message);
    }

    [Fact]
    public void AFailureReportedByASourceOfItsOwnKeepsItsTypeAndIsNotWrappedAgain()
    {
        Cell kids = Cell.List(Record(("size", Cell.Text("x"))));

        CellException error = Assert.Throws<CellException>(() => Mapper<CellNode>.Map(new LoudCellSource().Item(Record(("kids", kids)))));

        Assert.Equal("cell: Property 'size' could not be read into CellNode.Size (Int32): A number is wanted, and this is a Text.", error.Message);
    }

    [Fact]
    public void AFailingElementOfASourceThatReportsItsOwnTypeIsReportedOnceWithThePlace()
    {
        CellException error = Assert.Throws<CellException>(
            () => Mapper<CellCollections>.Map(new LoudCellSource().Item(Record(("numberList", Cell.List(Cell.Number(1), Cell.Text("x")))))));

        Assert.Equal(
            "cell: Property 'numberList' could not be read into CellCollections.NumberList (List`1): The element at index 1 could not be read as Int32: A number is wanted, and this is a Text.",
            error.Message);
    }

    // ---- a source that overrides nothing costs nothing

    private sealed class CountingNullSource : PlainCellSource
    {
        public int Asked { get; private set; }

        protected override bool IsNull(Cell item)
        {
            Asked++;
            return item.Kind == CellKind.Null;
        }
    }

    /// <summary>Hides the hooks with methods of its own: no override, so nothing may call them.</summary>
    private sealed class HidingCellSource : PlainCellSource
    {
        public int Asked { get; private set; }

        public new bool IsNull(Cell item)
        {
            Asked++;
            return true;
        }

        public new string? NotAnObject(Cell item)
        {
            Asked++;
            return "never";
        }
    }

    /// <summary>The override is in a class further up: it counts all the same.</summary>
    private sealed class InheritingCellSource : CellSource
    {
    }

    [Fact]
    public void ASourceThatOverridesNothingNeverHasItsHooksCalledAndReadsEveryCellAsAnItem()
    {
        HidingCellSource source = new();

        CellNode node = Mapper<CellNode>.Map(source.Item(Cell.Null));
        List<CellNode> all = Mapper<CellNode>.MapAll(source.Items([Cell.Number(1), Record(("name", Cell.Text("a")))]));

        Assert.NotNull(node);
        Assert.Equal(2, all.Count);
        Assert.Equal("a", all[1].Name);
        Assert.Equal(0, source.Asked);
    }

    [Fact]
    public void ASourceThatOverridesOneHookHasOnlyThatOneAskedOncePerObjectMadeAndOncePerValueAMemberCanHoldNullFor()
    {
        CountingNullSource source = new();

        // Not a record, and the source does not say so: read as an object without values.
        Assert.NotNull(Mapper<CellNode>.Map(source.Item(Cell.Number(1))));
        Assert.Equal(1, source.Asked);

        // The root, the text a member holds (it can be null), and the nested object; the size is an int, which has no null.
        Mapper<CellNode>.Map(source.Item(Record(("name", Cell.Text("a")), ("next", Record(("size", Cell.Number(2)))))));
        Assert.Equal(4, source.Asked);

        // An int has no null: the item is read as any other and nothing is asked.
        Assert.Equal(4, Mapper<int>.Map(source.Item(Cell.Number(4))));
        Assert.Equal(4, source.Asked);
    }

    [Fact]
    public void AnOverrideInAClassFurtherUpIsFound()
    {
        InheritingCellSource source = new();

        Assert.Null(Mapper<CellNode>.Map(source.Item(Cell.Null)));
        Assert.Throws<DataException>(() => Mapper<CellNode>.Map(source.Item(Cell.Number(1))));
        Assert.Equal(2, source.NullTests);
        Assert.Equal(1, source.Refusals);
    }
}
