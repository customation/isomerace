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

        Assert.Null(source.Map<CellNode>(Cell.Null));
        Assert.Null(source.Map<string>(Cell.Null));
        Assert.Null(source.Map<int?>(Cell.Null));
        Assert.Null(source.Map<List<CellNode>>(Cell.Null));
    }

    [Fact]
    public void WithoutAnOverrideANullCellIsAnOrdinaryItem()
    {
        PlainCellSource source = new();

        CellNode node = source.Map<CellNode>(Cell.Null);

        Assert.NotNull(node);
        Assert.Null(node.Name);
    }

    [Fact]
    public void ANullItemWhereTheTargetHasNoNullIsReadAndFailsWithTheSourcesOwnMessage()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => source.Map<int>(Cell.Null));

        Assert.EndsWith("A number is wanted, and this is a Null.", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void ANullItemIsNotAnObjectForAStructEither()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => source.Map<CellHollow>(Cell.Null));

        Assert.Equal("CellHollow could not be read: A record is wanted, and this is a Null.", error.Message);
    }

    [Fact]
    public void ANullNestedObjectLeavesTheMemberAsTheConstructorMadeIt()
    {
        CellSource source = new();

        CellHolder holder = source.Map<CellHolder>(Record(("inner", Cell.Null), ("numbers", Cell.Null)));

        Assert.Equal("made", holder.Inner.Name);
        Assert.Equal([7], holder.Numbers);
    }

    [Fact]
    public void ANullNestedObjectIsAMissingValueEvenWhenTheSourceReadsItAsPresent()
    {
        CellSource source = new();

        CellNode node = source.Map<CellNode>(Record(("name", Cell.Text("a")), ("next", Cell.Null)));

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

        CellCollections result = source.Map<CellCollections>(item);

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

        CellCollections result = source.Map<CellCollections>(Record(("maybeList", list), ("maybeArray", list), ("maybeSet", list)));

        Assert.Equal([1, null, 3], result.MaybeList);
        Assert.Equal([1, null, 3], result.MaybeArray);
        Assert.Equal(new HashSet<int?> { 1, null, 3 }, result.MaybeSet);
    }

    [Fact]
    public void ANullElementOfACollectionOfStringsIsNull()
    {
        CellSource source = new();
        Cell list = Cell.List(Cell.Text("a"), Cell.Null);

        CellCollections result = source.Map<CellCollections>(Record(("wordList", list), ("wordArray", list), ("wordSet", list)));

        Assert.Equal(["a", null], result.WordList);
        Assert.Equal(new string?[] { "a", null }, result.WordArray);
        Assert.Equal(new HashSet<string?> { "a", null }, result.WordSet);
    }

    [Fact]
    public void ANullElementWhereTheElementTypeHasNoNullFailsWithTheSourcesOwnMessageAndThePlace()
    {
        CellSource source = new();
        Cell list = Cell.List(Cell.Number(1), Cell.Null);

        DataException error = Assert.Throws<DataException>(() => source.Map<CellCollections>(Record(("numberList", list))));

        Assert.Equal(
            "Property 'numberList' could not be read into CellCollections.NumberList (List`1): The element at index 1 could not be read as Int32: A number is wanted, and this is a Null.",
            error.Message);

        error = Assert.Throws<DataException>(() => source.Map<CellCollections>(Record(("numberArray", list))));
        Assert.EndsWith("The element at index 1 could not be read as Int32: A number is wanted, and this is a Null.", error.Message);

        error = Assert.Throws<DataException>(() => source.Map<CellCollections>(Record(("numberSet", list))));
        Assert.EndsWith("The element at index 1 could not be read as Int32: A number is wanted, and this is a Null.", error.Message);
    }

    [Fact]
    public void FillingFromANullItemLeavesTheTargetAlone()
    {
        CellSource source = new();
        CellNode target = new() { Name = "kept", Size = 3 };

        CellNode result = source.Map(Cell.Null, target);

        Assert.Same(target, result);
        Assert.Equal("kept", target.Name);
        Assert.Equal(3, target.Size);
    }

    [Fact]
    public void FillingFromARecordSetsTheMembersItHas()
    {
        CellSource source = new();
        CellNode target = new() { Name = "kept", Size = 3 };

        source.Map(Record(("size", Cell.Number(9))), target);

        Assert.Equal("kept", target.Name);
        Assert.Equal(9, target.Size);
    }

    [Fact]
    public void MapAllAndStreamGiveNullForANullItem()
    {
        CellSource source = new();
        Cell[] items = [Record(("name", Cell.Text("a"))), Cell.Null, Record(("name", Cell.Text("b")))];

        List<CellNode> all = source.MapAll<CellNode>(items);
        List<CellNode> streamed = [.. source.Stream<CellNode>(items)];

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

        Assert.Null(source.Map<Label>(Token.None));
        Assert.Null(source.Map<Label>(null!));
        Assert.Equal("x", source.Map<Label>(new Token("x"))!.Text);

        Label label = new() { Text = "kept" };
        source.Map(Token.None, label);
        source.Map(null!, label);
        Assert.Equal("kept", label.Text);

        List<Label> all = source.MapAll<Label>([new Token("a"), Token.None, null!]);
        Assert.Equal(3, all.Count);
        Assert.Null(all[1]);
        Assert.Null(all[2]);
    }

    [Fact]
    public void TheSentinelIsAskedAboutOncePerObjectMadeAndOncePerValueAMemberCanHoldNullFor()
    {
        CellSource source = new();

        source.Map<CellNode>(Record(("name", Cell.Text("a")), ("next", Record(("name", Cell.Text("b"))))));

        // The root, the text of its name, the nested object, and the text of its name.
        Assert.Equal(4, source.NullTests);
    }

    // ---- NotAnObject

    [Fact]
    public void ARefusedRootIsReportedThroughFailedAsTheTypeThatCouldNotBeRead()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => source.Map<CellNode>(Cell.Number(5)));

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
            Assert.Throws<DataException>(() => source.MapAll<CellNode>([Record(), Cell.Number(1)])).Message);
        Assert.Equal(
            "CellNode could not be read: A record is wanted, and this is a Number.",
            Assert.Throws<DataException>(() => source.Stream<CellNode>([Cell.Number(1)]).ToList()).Message);
    }

    [Fact]
    public void ARefusedItemIsNotReadAtAll()
    {
        CellSource source = new();

        Assert.Throws<DataException>(() => source.Map<CellNode>(Cell.Number(5)));

        Assert.Empty(source.Looked);
    }

    [Fact]
    public void ARefusedNestedObjectIsReportedWithTheValueAndTheMemberAndNothingIsReadFromIt()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(
            () => source.Map<CellNode>(Record(("name", Cell.Text("a")), ("next", Cell.Number(5)))));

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

        DataException error = Assert.Throws<DataException>(() => source.Map<CellNode>(item));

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

        DataException error = Assert.Throws<DataException>(() => source.Map<CellNode>(item));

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
            () => source.Map<CellCollections>(Record(("nodeArray", Cell.List(Cell.Text("t"))))));
        Assert.Equal(
            "Property 'nodeArray' could not be read into CellCollections.NodeArray (CellNode[]): The element at index 0 could not be read as CellNode: A record is wanted, and this is a Text.",
            error.Message);

        error = Assert.Throws<DataException>(
            () => source.Map<CellCollections>(Record(("nodeSet", Cell.List(Record(), Cell.Text("t"))))));
        Assert.EndsWith("The element at index 1 could not be read as CellNode: A record is wanted, and this is a Text.", error.Message);
    }

    [Fact]
    public void AStructWithoutSettableMembersFromARefusedItemFails()
    {
        CellSource source = new();

        DataException error = Assert.Throws<DataException>(() => source.Map<CellHollow>(Cell.Number(1)));
        Assert.Equal("CellHollow could not be read: A record is wanted, and this is a Number.", error.Message);

        error = Assert.Throws<DataException>(() => source.Map<CellHollowHolder>(Record(("hollow", Cell.Text("x")))));
        Assert.Equal(
            "Property 'hollow' could not be read into CellHollowHolder.Hollow (CellHollow): A record is wanted, and this is a Text.",
            error.Message);

        Assert.Equal(default(CellHollow), source.Map<CellHollow>(Record()));
    }

    [Fact]
    public void ARecordIsNotRefusedAndAnItemReadAsASingleValueIsNotAsked()
    {
        CellSource source = new();

        Assert.Equal(5, source.Map<int>(Cell.Number(5)));
        Assert.Equal("t", source.Map<string>(Cell.Text("t")));
        Assert.Equal(0, source.Refusals);

        source.Map<CellNode>(Record());

        Assert.Equal(1, source.Refusals);
    }

    [Fact]
    public void AFillIsRefusedAsTheRootToo()
    {
        CellSource source = new();
        CellNode target = new() { Name = "kept" };

        DataException error = Assert.Throws<DataException>(() => source.Map(Cell.Number(2), target));

        Assert.Equal("CellNode could not be read: A record is wanted, and this is a Number.", error.Message);
        Assert.Equal("kept", target.Name);
    }

    [Fact]
    public void ASourceThatOverridesFailedGetsItsOwnExceptionTypeInEachCase()
    {
        LoudCellSource source = new();

        CellException root = Assert.Throws<CellException>(() => source.Map<CellNode>(Cell.Number(5)));
        Assert.Equal("cell: CellNode could not be read: A record is wanted, and this is a Number.", root.Message);

        CellException member = Assert.Throws<CellException>(() => source.Map<CellNode>(Record(("next", Cell.Number(5)))));
        Assert.Equal(
            "cell: Property 'next' could not be read into CellNode.Next (CellNode): A record is wanted, and this is a Number.",
            member.Message);

        CellException element = Assert.Throws<CellException>(() => source.Map<CellNode>(Record(("kids", Cell.List(Cell.Number(5))))));
        Assert.StartsWith("cell: Property 'kids' could not be read into CellNode.Kids (List`1): The element at index 0", element.Message);
        Assert.Equal(1, CountOf(element.Message, "cell:"));

        CellException fill = Assert.Throws<CellException>(() => source.Map(Cell.Number(5), new CellNode()));
        Assert.Equal("cell: CellNode could not be read: A record is wanted, and this is a Number.", fill.Message);

        CellException all = Assert.Throws<CellException>(() => source.MapAll<CellNode>([Cell.Text("t")]));
        Assert.Equal("cell: CellNode could not be read: A record is wanted, and this is a Text.", all.Message);
    }

    [Fact]
    public void ARefusedItemInsideAFailedReadOfAnotherValueIsReportedForTheValueItWas()
    {
        LoudCellSource source = new();

        // The size cannot be read; the failure of the next property is the one the record reports first.
        CellException error = Assert.Throws<CellException>(
            () => source.Map<CellNode>(Record(("size", Cell.Text("x")), ("next", Cell.Number(1)))));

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
