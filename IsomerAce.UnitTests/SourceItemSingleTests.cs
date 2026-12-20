using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A type the source converts an item to is one value, made by the conversion: as the root, as an element, as a
/// member and as the value of a dictionary, whatever members the type has.
/// </summary>
public sealed class SourceItemSingleTests
{
    /// <summary>A class with members of its own, converted from a text cell.</summary>
    internal sealed class Tag
    {
        public string Label { get; set; } = "unset";

        public int Size { get; set; } = 5;
    }

    /// <summary>A struct with members of its own, converted from a number cell.</summary>
    internal struct Money
    {
        public long Amount { get; set; }

        public string? Currency { get; set; }
    }

    /// <summary>A class an open conversion answers for.</summary>
    internal sealed class Gauge
    {
        public long Level { get; set; }

        public string Unit { get; set; } = "none";
    }

    /// <summary>A class nothing converts an item to.</summary>
    internal sealed class Plain
    {
        public string? Label { get; set; }
    }

    internal sealed class Holder
    {
        public Tag? Tag { get; set; }

        public Money Money { get; set; }

        public Money? Maybe { get; set; }

        public Gauge? Gauge { get; set; }

        public Plain? Plain { get; set; }

        public List<Tag?> Tags { get; set; } = [];

        public Tag?[] TagArray { get; set; } = [];

        public HashSet<Tag?> TagSet { get; set; } = [];

        public List<Money> Moneys { get; set; } = [];

        public Money[] MoneyArray { get; set; } = [];

        public HashSet<Money> MoneySet { get; set; } = [];

        public List<Money?> MaybeMoneys { get; set; } = [];

        public List<Gauge?> Gauges { get; set; } = [];

        public Gauge?[] GaugeArray { get; set; } = [];

        public HashSet<Gauge?> GaugeSet { get; set; } = [];
    }

    private sealed class ConvertingSource : CellSource
    {
        private static readonly Func<Cell, Gauge> Gauged = static cell
            => cell.Kind == CellKind.Number ? new Gauge { Level = (long)cell.Payload!, Unit = "m" } : throw Wrong("A number", cell);

        public ConvertingSource()
        {
            Convert<Cell, Tag>(static cell => cell.Kind == CellKind.Text ? new Tag { Label = (string)cell.Payload! } : throw Wrong("A text", cell));
            Convert<Cell, Money>(static cell => cell.Kind == CellKind.Number ? new Money { Amount = (long)cell.Payload!, Currency = "NOK" } : throw Wrong("A number", cell));
            Convert<Cell>(static wanted => wanted == typeof(Gauge) ? Gauged : null);
        }
    }

    private static Cell Record(params (string Name, Cell Value)[] members) => Cell.Record(members);

    // ---- as the root

    [Fact]
    public void AClassTheSourceConvertsToIsMadeByTheConversionAsTheRoot()
    {
        Tag tag = Mapper<Tag>.Map(new ConvertingSource().Item(Cell.Text("a")))!;

        Assert.Equal("a", tag.Label);
        Assert.Equal(5, tag.Size);
    }

    [Fact]
    public void AStructTheSourceConvertsToIsMadeByTheConversionAsTheRoot()
    {
        Money money = Mapper<Money>.Map(new ConvertingSource().Item(Cell.Number(7)));

        Assert.Equal(7, money.Amount);
        Assert.Equal("NOK", money.Currency);
    }

    [Fact]
    public void ATypeAnOpenConversionAnswersForIsMadeByTheConversionAsTheRoot()
    {
        Gauge gauge = Mapper<Gauge>.Map(new ConvertingSource().Item(Cell.Number(3)))!;

        Assert.Equal(3, gauge.Level);
        Assert.Equal("m", gauge.Unit);
    }

    [Fact]
    public void AnItemIsNotReadAsAnObjectWhereTheSourceConvertsToTheType()
    {
        // The item is a record with a member of the type's name: built from members it would be a Tag with that label.
        ConvertingSource source = new();

        DataException failure = Assert.Throws<DataException>(() => Mapper<Tag>.Map(source.Item(Record(("label", Cell.Text("x"))))));

        Assert.Contains("A text is wanted, and this is a Record.", failure.Message);
        Assert.Equal(0, source.Refusals);
    }

    [Fact]
    public void ATypeTheSourceDoesNotConvertToIsReadAsBefore()
    {
        Plain plain = Mapper<Plain>.Map(new ConvertingSource().Item(Record(("label", Cell.Text("x")))))!;

        Assert.Equal("x", plain.Label);
    }

    [Fact]
    public void AnObjectTheSourceDoesNotConvertToStillRefusesAnItemThatIsNoRecord()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Plain>.Map(new ConvertingSource().Item(Cell.Number(1))));

        Assert.Contains("A record is wanted, and this is a Number.", failure.Message);
    }

    [Fact]
    public void TheMethodsForARootAreBuiltByTheConversionToo()
    {
        ConvertingSource source = new();
        Cell[] cells = [Cell.Text("a"), Cell.Text("b")];

        Assert.Equal(["a", "b"], Mapper<Tag>.MapAll(source.Items(cells)).Select(tag => tag.Label));
        Assert.Equal(["a", "b"], Mapper<Tag>.Stream(source.Items(cells)).Select(tag => tag.Label));
        Assert.Equal("a", source.For<Tag>()(cells[0]).Label);
        Assert.Equal([1L, 2L], Mapper<Money>.MapAll(source.Items([Cell.Number(1), Cell.Number(2)])).Select(money => money.Amount));
        Assert.Equal([4L], Mapper<Gauge>.Stream(source.Items([Cell.Number(4)])).Select(gauge => gauge.Level));
    }

    [Fact]
    public void FillingAnExistingObjectOfSuchATypeIsRefusedAsForAnySingleValue()
    {
        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => Mapper<Tag>.Map(new ConvertingSource().Item(Cell.Text("a")), new Tag()));

        Assert.Contains("cannot be mapped onto an existing Tag", failure.Message);
    }

    // ---- null items

    [Fact]
    public void ANullItemGivesNullWhereTheTypeHasANull()
    {
        ConvertingSource source = new();

        Assert.Null(Mapper<Tag>.Map(source.Item(Cell.Null)));
        Assert.Null(Mapper<Gauge>.Map(source.Item(Cell.Null)));
        Assert.Null(Mapper<Money?>.Map(source.Item(Cell.Null)));
    }

    [Fact]
    public void ANullItemWhereTheTypeHasNoNullIsReadAsAnyOtherAndTheConversionSaysWhatIsWrong()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Money>.Map(new ConvertingSource().Item(Cell.Null)));

        Assert.Contains("A number is wanted, and this is a Null.", failure.Message);
    }

    // ---- as a member

    [Fact]
    public void ATypeTheSourceConvertsToIsMadeByTheConversionAsAMember()
    {
        Holder holder = Mapper<Holder>.Map(new ConvertingSource().Item(Record(
            ("tag", Cell.Text("t")), ("money", Cell.Number(5)), ("maybe", Cell.Number(6)), ("gauge", Cell.Number(8)), ("plain", Record(("label", Cell.Text("p")))))))!;

        Assert.Equal("t", holder.Tag!.Label);
        Assert.Equal(5, holder.Money.Amount);
        Assert.Equal(6, holder.Maybe!.Value.Amount);
        Assert.Equal(8, holder.Gauge!.Level);
        Assert.Equal("p", holder.Plain!.Label);
    }

    [Fact]
    public void ANullMemberIsLeftAsItWasAndANullableStructIsNull()
    {
        Holder holder = Mapper<Holder>.Map(new ConvertingSource().Item(Record(("tag", Cell.Null), ("maybe", Cell.Null), ("gauge", Cell.Null))))!;

        Assert.Null(holder.Tag);
        Assert.Null(holder.Maybe);
        Assert.Null(holder.Gauge);
    }

    [Fact]
    public void AFailingMemberNamesTheValueAndTheMember()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Holder>.Map(new ConvertingSource().Item(Record(("tag", Cell.Number(1))))));

        Assert.Contains("Property 'tag' could not be read into Holder.Tag (Tag)", failure.Message);
        Assert.Contains("A text is wanted, and this is a Number.", failure.Message);
    }

    // ---- as an element

    [Fact]
    public void ATypeTheSourceConvertsToIsMadeByTheConversionAsAnElementOfAListAnArrayAndASet()
    {
        Cell texts = Cell.List(Cell.Text("a"), Cell.Text("b"));
        Cell numbers = Cell.List(Cell.Number(1), Cell.Number(2));

        Holder holder = Mapper<Holder>.Map(new ConvertingSource().Item(Record(
            ("tags", texts), ("tagArray", texts), ("tagSet", texts),
            ("moneys", numbers), ("moneyArray", numbers), ("moneySet", numbers), ("maybeMoneys", numbers),
            ("gauges", numbers), ("gaugeArray", numbers), ("gaugeSet", numbers))))!;

        Assert.Equal(["a", "b"], holder.Tags.Select(tag => tag!.Label));
        Assert.Equal(["a", "b"], holder.TagArray.Select(tag => tag!.Label));
        Assert.Equal(["a", "b"], holder.TagSet.Select(tag => tag!.Label).Order());
        Assert.Equal([1L, 2L], holder.Moneys.Select(money => money.Amount));
        Assert.Equal([1L, 2L], holder.MoneyArray.Select(money => money.Amount));
        Assert.Equal([1L, 2L], holder.MoneySet.Select(money => money.Amount).Order());
        Assert.Equal([1L, 2L], holder.MaybeMoneys.Select(money => money!.Value.Amount));
        Assert.Equal([1L, 2L], holder.Gauges.Select(gauge => gauge!.Level));
        Assert.Equal([1L, 2L], holder.GaugeArray.Select(gauge => gauge!.Level));
        Assert.Equal([1L, 2L], holder.GaugeSet.Select(gauge => gauge!.Level).Order());
    }

    [Fact]
    public void ANullElementIsNullWhereTheTypeHasANull()
    {
        Cell texts = Cell.List(Cell.Text("a"), Cell.Null);
        Cell numbers = Cell.List(Cell.Number(1), Cell.Null);

        Holder holder = Mapper<Holder>.Map(new ConvertingSource().Item(Record(("tags", texts), ("tagArray", texts), ("maybeMoneys", numbers), ("gauges", numbers))))!;

        Assert.Equal(["a", null], holder.Tags.Select(tag => tag?.Label));
        Assert.Equal(["a", null], holder.TagArray.Select(tag => tag?.Label));
        Assert.Equal([1L, null], holder.MaybeMoneys.Select(money => money?.Amount));
        Assert.Equal([1L, null], holder.Gauges.Select(gauge => gauge?.Level));
    }

    [Fact]
    public void ANullElementWhereTheTypeHasNoNullIsReadAsAnyOtherAndNamedByItsPlace()
    {
        Cell numbers = Cell.List(Cell.Number(1), Cell.Null);

        DataException failure = Assert.Throws<DataException>(() => Mapper<Holder>.Map(new ConvertingSource().Item(Record(("moneys", numbers)))));

        Assert.Contains("The element at index 1 could not be read as Money: A number is wanted, and this is a Null.", failure.Message);
    }

    [Fact]
    public void AFailingConversionOfAnElementIsNamedByItsPlace()
    {
        Cell items = Cell.List(Cell.Text("a"), Cell.Text("b"), Cell.Number(3));

        DataException list = Assert.Throws<DataException>(() => Mapper<Holder>.Map(new ConvertingSource().Item(Record(("tags", items)))));
        DataException array = Assert.Throws<DataException>(() => Mapper<Holder>.Map(new ConvertingSource().Item(Record(("tagArray", items)))));
        DataException set = Assert.Throws<DataException>(() => Mapper<Holder>.Map(new ConvertingSource().Item(Record(("tagSet", items)))));

        Assert.Contains("Property 'tags' could not be read into Holder.Tags (List`1)", list.Message);
        Assert.Contains("The element at index 2 could not be read as Tag: A text is wanted, and this is a Number.", list.Message);
        Assert.Contains("The element at index 2 could not be read as Tag: A text is wanted, and this is a Number.", array.Message);
        Assert.Contains("The element at index 2 could not be read as Tag: A text is wanted, and this is a Number.", set.Message);
    }

    [Fact]
    public void AFailingConversionOfAnElementThatAnOpenConversionMakesIsNamedByItsPlace()
    {
        DataException failure = Assert.Throws<DataException>(
            () => Mapper<Holder>.Map(new ConvertingSource().Item(Record(("gauges", Cell.List(Cell.Number(1), Cell.Text("x")))))));

        Assert.Contains("The element at index 1 could not be read as Gauge: A number is wanted, and this is a Text.", failure.Message);
    }

    // ---- a source that lists its names is not changed

    private sealed class ListingSource : Source<string>
    {
        public ListingSource() => Convert<string, Tag>(static text => new Tag { Label = "converted " + text });

        protected override IReadOnlyList<string>? Names => ["Label"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => names[0] == "Label" ? Of(static text => text, "Label") : null;
    }

    [Fact]
    public void ASourceThatListsItsNamesBuildsTheTypeFromItsValuesAsBefore()
    {
        Tag tag = Mapper<Tag>.Map(new ListingSource().Item("x"))!;

        Assert.Equal("x", tag.Label);
    }

    // ---- the question is asked while a method is compiled

    [Fact]
    public void TheOpenConversionIsAskedOncePerTypeInACompilationAndNeverForAnItem()
    {
        List<Type> asked = [];
        CountingSource source = new(asked);

        Func<Cell, Gauge> map = source.For<Gauge>();
        int compiled = asked.Count;

        for (int i = 0; i < 5; i++)
        {
            map(Cell.Number(i));
        }

        Assert.Equal(1, compiled);
        Assert.Equal(compiled, asked.Count);
    }

    private sealed class CountingSource : CellSource
    {
        private static readonly Func<Cell, Gauge> Gauged = static cell => new Gauge { Level = (long)cell.Payload! };

        public CountingSource(List<Type> asked)
        {
            Convert<Cell>(wanted =>
            {
                asked.Add(wanted);
                return wanted == typeof(Gauge) ? Gauged : null;
            });
        }
    }
}
