using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source says which of its items is null (<c>IsNull</c>) and which cannot be
/// read value by value (<c>NotAnObject</c>). The items here are structs, so
/// that no null reference is involved, and a source with reference items that
/// has a sentinel of its own.
/// </summary>
public sealed class SourceItemKindTests
{
    private static Cell Record(params (string Name, Cell Value)[] members) => Cell.Record(members);

    /// <summary>A reference item with a null object of its own.</summary>
    private sealed class Token(string text)
    {
        public static readonly Token None = new("none");

        public string Text => text;
    }

    private sealed class Label
    {
        public string? Text { get; set; }
    }

    private sealed class TokenSource : Source<Token>
    {
        public override bool PrefixedValues => false;

        protected override bool IsNull(Token item) => ReferenceEquals(item, Token.None);

        protected override SourceValue<Token>? Find(IReadOnlyList<string> names)
            => names[0] == "Text" ? Of(static token => token.Text, "Property 'text'") : null;
    }

    // ---- IsNull

    [Fact]
    public void ANullItemGivesNullForTheRootWhereTheTargetHasANull()
    {
        CellSource source = new();

        Assert.Null(Mapper<CellNode>.Map(source.Item(Cell.Null)));
        Assert.Null(Mapper<string>.Map(source.Item(Cell.Null)));
        Assert.Null(Mapper<int?>.Map(source.Item(Cell.Null)));
        Assert.Null(Mapper<List<CellNode>>.Map(source.Item(Cell.Null)));
    }

    [Fact]
    public void WithoutAnOverrideANullCellIsAnOrdinaryItem()
    {
        PlainCellSource source = new();

        CellNode node = Mapper<CellNode>.Map(source.Item(Cell.Null));

        Assert.NotNull(node);
        Assert.Null(node.Name);
    }

    [Fact]
    public void ANullItemWhereTheTargetHasNoNullIsReadAndFailsWithTheSourcesOwnMessage()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => Mapper<int>.Map(source.Item(Cell.Null)));

        Assert.EndsWith("A number is wanted, and this is a Null.", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void ANullItemIsNotAnObjectForAStructEither()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => Mapper<CellHollow>.Map(source.Item(Cell.Null)));

        Assert.Equal("CellHollow could not be read: A record is wanted, and this is a Null.", error.Message);
    }

    [Fact]
    public void ANullNestedObjectLeavesTheMemberAsTheConstructorMadeIt()
    {
        CellSource source = new();

        CellHolder holder = Mapper<CellHolder>.Map(source.Item(Record(("inner", Cell.Null), ("numbers", Cell.Null))));

        Assert.Equal("made", holder.Inner.Name);
        Assert.Equal([7], holder.Numbers);
    }

    [Fact]
    public void ANullNestedObjectIsAMissingValueEvenWhenTheSourceReadsItAsPresent()
    {
        CellSource source = new();

        CellNode node = Mapper<CellNode>.Map(source.Item(Record(("name", Cell.Text("a")), ("next", Cell.Null))));

        Assert.Equal("a", node.Name);
        Assert.Null(node.Next);
    }

    [Fact]
    public void ANullElementOfACollectionOfObjectsIsANullElement()
    {
        CellSource source = new();
        Cell item = Record(
            ("nodeList", Cell.List(Record(("name", Cell.Text("a"))), Cell.Null)),
            ("nodeArray", Cell.List(Cell.Null, Record(("name", Cell.Text("b"))))),
            ("nodeSet", Cell.List(Cell.Null, Record(("name", Cell.Text("c"))))));

        CellCollections result = Mapper<CellCollections>.Map(source.Item(item));

        Assert.Equal(2, result.NodeList.Count);
        Assert.Equal("a", result.NodeList[0]!.Name);
        Assert.Null(result.NodeList[1]);
        Assert.Null(result.NodeArray[0]);
        Assert.Equal("b", result.NodeArray[1]!.Name);
        Assert.Equal(2, result.NodeSet.Count);
        Assert.Contains(null, result.NodeSet);
    }

    [Fact]
    public void ANullElementOfACollectionOfNullableValuesIsNull()
    {
        CellSource source = new();
        Cell list = Cell.List(Cell.Number(1), Cell.Null, Cell.Number(3));

        CellCollections result = Mapper<CellCollections>.Map(source.Item(Record(("maybeList", list), ("maybeArray", list), ("maybeSet", list))));

        Assert.Equal([1, null, 3], result.MaybeList);
        Assert.Equal([1, null, 3], result.MaybeArray);
        Assert.Equal(new HashSet<int?> { 1, null, 3 }, result.MaybeSet);
    }

    [Fact]
    public void ANullElementOfACollectionOfStringsIsNull()
    {
        CellSource source = new();
        Cell list = Cell.List(Cell.Text("a"), Cell.Null);

        CellCollections result = Mapper<CellCollections>.Map(source.Item(Record(("wordList", list), ("wordArray", list), ("wordSet", list))));

        Assert.Equal(["a", null], result.WordList);
        Assert.Equal(new string?[] { "a", null }, result.WordArray);
        Assert.Equal(new HashSet<string?> { "a", null }, result.WordSet);
    }

    [Fact]
    public void ANullElementWhereTheElementTypeHasNoNullFailsWithTheSourcesOwnMessageAndThePlace()
    {
        CellSource source = new();
        Cell list = Cell.List(Cell.Number(1), Cell.Null);

        DataException error = Assert.Throws<DataException>(() => Mapper<CellCollections>.Map(source.Item(Record(("numberList", list)))));

        Assert.Equal(
            "Property 'numberList' could not be read into CellCollections.NumberList (List`1): The element at index 1 could not be read as Int32: A number is wanted, and this is a Null.",
            error.Message);

        error = Assert.Throws<DataException>(() => Mapper<CellCollections>.Map(source.Item(Record(("numberArray", list)))));
        Assert.EndsWith("The element at index 1 could not be read as Int32: A number is wanted, and this is a Null.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<CellCollections>.Map(source.Item(Record(("numberSet", list)))));
        Assert.EndsWith("The element at index 1 could not be read as Int32: A number is wanted, and this is a Null.", error.Message);
    }

    [Fact]
    public void FillingFromANullItemLeavesTheTargetAlone()
    {
        CellSource source = new();
        CellNode target = new() { Name = "kept", Size = 3 };

        CellNode result = Mapper<CellNode>.Map(source.Item(Cell.Null), target);

        Assert.Same(target, result);
        Assert.Equal("kept", target.Name);
        Assert.Equal(3, target.Size);
    }

    [Fact]
    public void FillingFromARecordSetsTheMembersItHas()
    {
        CellSource source = new();
        CellNode target = new() { Name = "kept", Size = 3 };

        Mapper<CellNode>.Map(source.Item(Record(("size", Cell.Number(9)))), target);

        Assert.Equal("kept", target.Name);
        Assert.Equal(9, target.Size);
    }

    [Fact]
    public void MapAllAndStreamGiveNullForANullItem()
    {
        CellSource source = new();
        Cell[] items = [Record(("name", Cell.Text("a"))), Cell.Null, Record(("name", Cell.Text("b")))];

        List<CellNode> all = Mapper<CellNode>.MapAll(source.Items(items));
        List<CellNode> streamed = [.. Mapper<CellNode>.Stream(source.Items(items))];

        foreach (List<CellNode> result in new[] { all, streamed })
        {
            Assert.Equal(3, result.Count);
            Assert.Equal("a", result[0].Name);
            Assert.Null(result[1]);
            Assert.Equal("b", result[2].Name);
        }
    }

    [Fact]
    public void ASourceWithReferenceItemsSaysWhichItemIsNullAndANullReferenceStaysNull()
    {
        TokenSource source = new();

        Assert.Null(Mapper<Label>.Map(source.Item(Token.None)));
        Assert.Null(Mapper<Label>.Map(source.Item(null!)));
        Assert.Equal("x", Mapper<Label>.Map(source.Item(new Token("x")))!.Text);

        Label label = new() { Text = "kept" };
        Mapper<Label>.Map(source.Item(Token.None), label);
        Mapper<Label>.Map(source.Item(null!), label);
        Assert.Equal("kept", label.Text);

        List<Label> all = Mapper<Label>.MapAll(source.Items([new Token("a"), Token.None, null!]));
        Assert.Equal(3, all.Count);
        Assert.Null(all[1]);
        Assert.Null(all[2]);
    }

    [Fact]
    public void TheSentinelIsAskedAboutOncePerObjectMadeAndOncePerValueAMemberCanHoldNullFor()
    {
        CellSource source = new();

        Mapper<CellNode>.Map(source.Item(Record(("name", Cell.Text("a")), ("next", Record(("name", Cell.Text("b")))))));

        // The root, the text of its name, the nested object, and the text of its name.
        Assert.Equal(4, source.NullTests);
    }

    // ---- NotAnObject

    [Fact]
    public void ARefusedRootIsReportedThroughFailedAsTheTypeThatCouldNotBeRead()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => Mapper<CellNode>.Map(source.Item(Cell.Number(5))));

        Assert.Equal("CellNode could not be read: A record is wanted, and this is a Number.", error.Message);
        Assert.IsAssignableFrom<InvalidOperationException>(error.InnerException);
    }

    [Fact]
    public void ARefusedRootIsReportedTheSameWayFromForAndMapAll()
    {
        CellSource source = new();

        Func<Cell, CellNode> map = source.For<CellNode>();

        Assert.Equal("CellNode could not be read: A record is wanted, and this is a Text.", Assert.Throws<DataException>(() => map(Cell.Text("x"))).Message);
        Assert.Equal(
            "CellNode could not be read: A record is wanted, and this is a Number.",
            Assert.Throws<DataException>(() => Mapper<CellNode>.MapAll(source.Items([Record(), Cell.Number(1)]))).Message);
        Assert.Equal(
            "CellNode could not be read: A record is wanted, and this is a Number.",
            Assert.Throws<DataException>(() => Mapper<CellNode>.Stream(source.Items([Cell.Number(1)])).ToList()).Message);
    }

    [Fact]
    public void ARefusedItemIsNotReadAtAll()
    {
        CellSource source = new();

        Assert.Throws<DataException>(() => Mapper<CellNode>.Map(source.Item(Cell.Number(5))));

        Assert.Empty(source.Looked);
    }

    [Fact]
    public void ARefusedNestedObjectIsReportedWithTheValueAndTheMemberAndNothingIsReadFromIt()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(
            () => Mapper<CellNode>.Map(source.Item(Record(("name", Cell.Text("a")), ("next", Cell.Number(5))))));

        Assert.Equal(
            "Property 'next' could not be read into CellNode.Next (CellNode): A record is wanted, and this is a Number.",
            error.Message);

        // The root's own values were looked for; the number was not looked into.
        Assert.DoesNotContain(CellKind.Number, source.Looked);
    }

    [Fact]
    public void ARefusalIsReportedOnceWhateverTheDepth()
    {
        CellSource source = new();
        Cell item = Record(("next", Record(("next", Record(("next", Cell.Text("deep")))))));

        DataException error = Assert.Throws<DataException>(() => Mapper<CellNode>.Map(source.Item(item)));

        Assert.Equal(
            "Property 'next' could not be read into CellNode.Next (CellNode): A record is wanted, and this is a Text.",
            error.Message);
        Assert.Equal(1, CountOf(error.Message, "could not be read"));
        Assert.DoesNotContain("CellNode could not be read:", error.Message);
    }

    [Fact]
    public void ARefusedElementOfACollectionMemberIsReportedWithTheMemberAndThePlace()
    {
        CellSource source = new();
        Cell item = Record(("kids", Cell.List(Record(("name", Cell.Text("a"))), Cell.Number(5))));

        DataException error = Assert.Throws<DataException>(() => Mapper<CellNode>.Map(source.Item(item)));

        Assert.Equal(
            "Property 'kids' could not be read into CellNode.Kids (List`1): The element at index 1 could not be read as CellNode: A record is wanted, and this is a Number.",
            error.Message);
        Assert.Equal(1, CountOf(error.Message, "could not be read into"));
        Assert.DoesNotContain("CellNode could not be read:", error.Message);
    }

    [Fact]
    public void ARefusedElementOfAnArrayOrASetIsReportedTheSameWay()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(
            () => Mapper<CellCollections>.Map(source.Item(Record(("nodeArray", Cell.List(Cell.Text("t")))))));
        Assert.Equal(
            "Property 'nodeArray' could not be read into CellCollections.NodeArray (CellNode[]): The element at index 0 could not be read as CellNode: A record is wanted, and this is a Text.",
            error.Message);

        error = Assert.Throws<DataException>(
            () => Mapper<CellCollections>.Map(source.Item(Record(("nodeSet", Cell.List(Record(), Cell.Text("t")))))));
        Assert.EndsWith("The element at index 1 could not be read as CellNode: A record is wanted, and this is a Text.", error.Message);
    }

    [Fact]
    public void AStructWithoutSettableMembersFromARefusedItemFails()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => Mapper<CellHollow>.Map(source.Item(Cell.Number(1))));
        Assert.Equal("CellHollow could not be read: A record is wanted, and this is a Number.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<CellHollowHolder>.Map(source.Item(Record(("hollow", Cell.Text("x"))))));
        Assert.Equal(
            "Property 'hollow' could not be read into CellHollowHolder.Hollow (CellHollow): A record is wanted, and this is a Text.",
            error.Message);

        Assert.Equal(default(CellHollow), Mapper<CellHollow>.Map(source.Item(Record())));
    }

    [Fact]
    public void ARecordIsNotRefusedAndAnItemReadAsASingleValueIsNotAsked()
    {
        CellSource source = new();

        Assert.Equal(5, Mapper<int>.Map(source.Item(Cell.Number(5))));
        Assert.Equal("t", Mapper<string>.Map(source.Item(Cell.Text("t"))));
        Assert.Equal(0, source.Refusals);

        Mapper<CellNode>.Map(source.Item(Record()));

        Assert.Equal(1, source.Refusals);
    }

    [Fact]
    public void AFillIsRefusedAsTheRootToo()
    {
        CellSource source = new();
        CellNode target = new() { Name = "kept" };

        DataException error = Assert.Throws<DataException>(() => Mapper<CellNode>.Map(source.Item(Cell.Number(2)), target));

        Assert.Equal("CellNode could not be read: A record is wanted, and this is a Number.", error.Message);
        Assert.Equal("kept", target.Name);
    }

    [Fact]
    public void ASourceThatOverridesFailedGetsItsOwnExceptionTypeInEachCase()
    {
        LoudCellSource source = new();

        CellException root = Assert.Throws<CellException>(() => Mapper<CellNode>.Map(source.Item(Cell.Number(5))));
        Assert.Equal("cell: CellNode could not be read: A record is wanted, and this is a Number.", root.Message);

        CellException member = Assert.Throws<CellException>(() => Mapper<CellNode>.Map(source.Item(Record(("next", Cell.Number(5))))));
        Assert.Equal(
            "cell: Property 'next' could not be read into CellNode.Next (CellNode): A record is wanted, and this is a Number.",
            member.Message);

        CellException element = Assert.Throws<CellException>(() => Mapper<CellNode>.Map(source.Item(Record(("kids", Cell.List(Cell.Number(5)))))));
        Assert.StartsWith("cell: Property 'kids' could not be read into CellNode.Kids (List`1): The element at index 0", element.Message);
        Assert.Equal(1, CountOf(element.Message, "cell:"));

        CellException fill = Assert.Throws<CellException>(() => Mapper<CellNode>.Map(source.Item(Cell.Number(5)), new CellNode()));
        Assert.Equal("cell: CellNode could not be read: A record is wanted, and this is a Number.", fill.Message);

        CellException all = Assert.Throws<CellException>(() => Mapper<CellNode>.MapAll(source.Items([Cell.Text("t")])));
        Assert.Equal("cell: CellNode could not be read: A record is wanted, and this is a Text.", all.Message);
    }

    [Fact]
    public void ARefusedItemInsideAFailedReadOfAnotherValueIsReportedForTheValueItWas()
    {
        LoudCellSource source = new();

        // The size cannot be read; the failure of the next property is the one the record reports first.
        CellException error = Assert.Throws<CellException>(
            () => Mapper<CellNode>.Map(source.Item(Record(("size", Cell.Text("x")), ("next", Cell.Number(1))))));

        Assert.Equal(1, CountOf(error.Message, "cell:"));
    }

    private static int CountOf(string text, string part)
    {
        int count = 0;

        for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
