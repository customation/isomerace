using System.Globalization;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A source of one's own: lines of fixed-width text, with the layout held in the
/// source. Every member of a line is found by name, read as text, and read
/// again as a number where a member wants exactly that. Nothing here is registered.
/// </summary>
public sealed class LineSourceTests
{
    private enum Status
    {
        Active = 1,
        Closed = 2,
    }

    private sealed class Address
    {
        public string? Street { get; set; }

        public string? City { get; set; }
    }

    private sealed class Person
    {
        public int Id { get; set; }

        public string Name { get; set; } = "unnamed";

        public DateTime Born { get; set; }

        public decimal Score { get; set; }

        public long Rank { get; set; }

        public Status Status { get; set; }

        public int? Level { get; set; }

        public string Note { get; set; } = "none";

        public Address? Home { get; set; }
    }

    private sealed record Entry(int Id, string Name, decimal Score);

    private sealed class Reversed
    {
        public string? C { get; set; }

        public string? B { get; set; }

        public string? A { get; set; }
    }

    private readonly record struct Field(string Name, int Start, int Width);

    /// <summary>Fields of fixed width; each is found by its name, ignoring case.</summary>
    private class LineSource(params Field[] layout) : Source<string>
    {
        protected Field[] Fields => layout;

        public override string Description => "the line's fields";

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                foreach (Field field in layout)
                {
                    if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Of<Field, string>(Text, field, $"Field '{field.Name}' at {field.Start}")
                            .Unless(IsBlank, field)
                            .Or<Field, int>(ToInt, field)
                            .Or<Field, decimal>(ToDecimal, field);
                    }
                }
            }

            return null;
        }

        private static string Text(string line, Field field) => line.Substring(field.Start, field.Width).Trim();

        private static bool IsBlank(string line, Field field) => Text(line, field).Length == 0;

        private static int ToInt(string line, Field field) => int.Parse(Text(line, field), CultureInfo.InvariantCulture);

        private static decimal ToDecimal(string line, Field field) => decimal.Parse(Text(line, field), CultureInfo.InvariantCulture);
    }

    /// <summary>The same fields, listed in order: for tuples and for a single value.</summary>
    private sealed class NamedLineSource(params Field[] layout) : LineSource(layout)
    {
        protected override IReadOnlyList<string>? Names => [.. Fields.Select(column => column.Name)];
    }

    private static readonly Field[] Layout =
    [
        new("Id", 0, 4), new("Name", 4, 12), new("Born", 16, 10), new("Score", 26, 8), new("Rank", 34, 4),
        new("Status", 38, 8), new("Level", 46, 3), new("Note", 49, 8), new("HomeStreet", 57, 10), new("HomeCity", 67, 8),
    ];

    private static string Line(
        string id, string name, string born, string score, string rank, string status, string level, string note, string street, string city)
        => id.PadRight(4) + name.PadRight(12) + born.PadRight(10) + score.PadRight(8) + rank.PadRight(4)
            + status.PadRight(8) + level.PadRight(3) + note.PadRight(8) + street.PadRight(10) + city.PadRight(8);

    private static readonly string Ada = Line("42", "Ada", "1815-12-10", "123.5", "7", "Active", "9", "pioneer", "Main St", "London");

    private static readonly string Blank = Line("43", "", "1900-01-02", "", "8", "closed", "", "", "", "");

    private static readonly LineSource People = new(Layout);

    [Fact]
    public void ALineBecomesAnObjectWithEveryMemberConverted()
    {
        Person person = People.Map<Person>(Ada);

        Assert.Equal(42, person.Id);
        Assert.Equal("Ada", person.Name);
        Assert.Equal(new DateTime(1815, 12, 10), person.Born);
        Assert.Equal(123.5m, person.Score);
        Assert.Equal(7L, person.Rank);
        Assert.Equal(Status.Active, person.Status);
        Assert.Equal(9, person.Level);
        Assert.Equal("pioneer", person.Note);
    }

    [Fact]
    public void ANestedObjectIsBuiltFromTheFieldsNamedWithItsNameInFront()
    {
        Person person = People.Map<Person>(Ada);

        Assert.NotNull(person.Home);
        Assert.Equal("Main St", person.Home.Street);
        Assert.Equal("London", person.Home.City);
    }

    [Fact]
    public void AnEnumIsReadByNameIgnoringCase()
    {
        Assert.Equal(Status.Closed, People.Map<Person>(Blank).Status);
    }

    [Fact]
    public void ABlankFieldLeavesTheMemberAsTheConstructorMadeIt()
    {
        Person person = People.Map<Person>(Blank);

        Assert.Equal("unnamed", person.Name);
        Assert.Equal("none", person.Note);
        Assert.Equal(0m, person.Score);
        Assert.Null(person.Level);
        Assert.Null(person.Home);
    }

    [Fact]
    public void AnObjectWithOnlyBlankNestedFieldsGetsNoNestedObject()
    {
        Assert.Null(People.Map<Person>(Blank).Home);
        Assert.NotNull(People.Map<Person>(Ada).Home);
    }

    [Fact]
    public void AConstructorIsFilledFromTheFieldsAndAMissingArgumentIsTheTypesDefault()
    {
        Entry full = People.Map<Entry>(Ada);
        Entry blank = People.Map<Entry>(Blank);

        Assert.Equal(new Entry(42, "Ada", 123.5m), full);
        Assert.Equal(new Entry(43, null!, 0m), blank);
    }

    [Fact]
    public void AnExistingObjectIsFilledAndReturned()
    {
        Person existing = new() { Name = "keep", Note = "kept", Level = 3 };

        Person returned = People.Map(Blank, existing);

        Assert.Same(existing, returned);
        Assert.Equal(43, existing.Id);
        Assert.Equal("keep", existing.Name);
        Assert.Equal("kept", existing.Note);
        Assert.Equal(3, existing.Level);
    }

    [Fact]
    public void FillingWithoutATargetIsAnError()
    {
        Assert.Throws<ArgumentNullException>(() => People.Map<Person>(Ada, null!));
    }

    [Fact]
    public void ANullLineGivesTheDefault()
    {
        Assert.Null(People.Map<Person>(null!));
        Assert.Equal(0, People.Map<int>(null!));
    }

    [Fact]
    public void ANullLeavesAnExistingObjectAsItIs()
    {
        Person existing = new() { Name = "keep" };

        Assert.Same(existing, People.Map(null!, existing));
        Assert.Equal("keep", existing.Name);
    }

    [Fact]
    public void TheCompiledMethodIsTheOneMapUsesAndIsKept()
    {
        Func<string, Person> map = People.For<Person>();

        Assert.Same(map, People.For<Person>());
        Assert.Equal(42, map(Ada).Id);
        Assert.NotSame(People.For<Entry>(), (object)map);
    }

    [Fact]
    public void EveryLineIsMappedInOrder()
    {
        List<Person> people = People.MapAll<Person>([Ada, Blank, Ada]);

        Assert.Equal([42, 43, 42], people.Select(person => person.Id));
    }

    [Fact]
    public void MappingEveryLineOfNothingGivesNothing()
    {
        Assert.Empty(People.MapAll<Person>([]));
        Assert.Throws<ArgumentNullException>(() => People.MapAll<Person>(null!));
    }

    [Fact]
    public void ATupleIsFilledByPositionFromTheNamedFields()
    {
        NamedLineSource named = new(Layout);

        Assert.Equal((42, "Ada"), named.Map<(int, string)>(Ada));
        Assert.Equal((42, "Ada", new DateTime(1815, 12, 10)), named.Map<(int, string, DateTime)>(Ada));
    }

    [Fact]
    public void AScalarIsMadeFromTheFirstField()
    {
        NamedLineSource named = new(Layout);

        Assert.Equal(42, named.Map<int>(Ada));
        Assert.Equal(42L, named.Map<long>(Ada));
        Assert.Equal("42", named.Map<string>(Ada));
    }

    [Fact]
    public void ASingleValueFromASourceWithNamesButNoFieldsIsAnError()
    {
        NamedLineSource none = new();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => none.For<int>());

        Assert.Equal("A Int32 cannot be read: the line's fields has no values.", error.Message);
    }

    [Fact]
    public void ObjectsAreStillFilledFromASourceWithNames()
    {
        Assert.Equal(42, new NamedLineSource(Layout).Map<Person>(Ada).Id);
    }

    [Fact]
    public void AnObjectTargetWithoutNamesTakesNoSingleValue()
    {
        // Without names there is no first field: the item itself is the single value, and it is text.
        Assert.Equal("Ada pioneer", People.Map<string>("Ada pioneer"));
    }

    // ---- reading in order -------------------------------------------------------------------

    /// <summary>A source whose values can only be read once and in their order: it logs what was read.</summary>
    private sealed class OrderedSource : Source<string>
    {
        public List<string> Log { get; } = [];

        public override bool ReadsInOrder => true;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            int index = Array.FindIndex(["A", "B", "C"], letter => string.Equals(letter, names[0], StringComparison.OrdinalIgnoreCase));

            return index < 0
                ? null
                : Of(line =>
                {
                    Log.Add(names[0]);
                    return line.Substring(index, 1);
                }, $"Position {index}").At(index);
        }
    }

    [Fact]
    public void ValuesAreReadInTheSourcesOrderWhateverOrderTheTargetHasThem()
    {
        OrderedSource source = new();

        Reversed result = source.Map<Reversed>("xyz");

        Assert.Equal(["A", "B", "C"], source.Log);
        Assert.Equal("x", result.A);
        Assert.Equal("y", result.B);
        Assert.Equal("z", result.C);
    }

    // ---- how a value becomes what a member wants ---------------------------------------------

    private sealed class Rules
    {
        public int AsInt { get; set; }

        public long AsLong { get; set; }

        public float AsFloat { get; set; }

        public short AsShort { get; set; }

        public decimal AsDecimal { get; set; }

        public TimeSpan AsSpan { get; set; }

        public string? AsText { get; set; }

        public int? AsNullableInt { get; set; }
    }

    /// <summary>
    /// Every name is the item itself. What each member got shows which way it was read:
    /// an alternative adds 1000, the long conversion 2000, the double conversion 3000.
    /// </summary>
    private sealed class RuleSource : Source<string>
    {
        public RuleSource()
        {
            Convert<string, double>(static text => double.Parse(text, CultureInfo.InvariantCulture) + 3000);
            Convert<string, long>(static text => long.Parse(text, CultureInfo.InvariantCulture) + 2000);
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => Of(static text => text, "The line")
                .Or(static text => int.Parse(text, CultureInfo.InvariantCulture) + 1000);
    }

    [Fact]
    public void AnAlternativeOfExactlyTheMembersTypeIsPicked()
    {
        Assert.Equal(1007, new RuleSource().Map<Rules>("7").AsInt);
    }

    [Fact]
    public void ANullableMemberIsReadAsItsValueType()
    {
        Assert.Equal(1007, new RuleSource().Map<Rules>("7").AsNullableInt);
    }

    [Fact]
    public void ARegisteredConversionToExactlyTheMembersTypeIsUsed()
    {
        Assert.Equal(2007L, new RuleSource().Map<Rules>("7").AsLong);
    }

    [Fact]
    public void ARegisteredConversionTheEngineCanContinueFromIsUsedForOtherTypes()
    {
        Rules rules = new RuleSource().Map<Rules>("7");

        // Both conversions lead on to these types; the one registered first is used.
        Assert.Equal(3007f, rules.AsFloat);
        Assert.Equal((short)3007, rules.AsShort);
        Assert.Equal(3007m, rules.AsDecimal);
    }

    [Fact]
    public void AValueNothingConvertsIsGivenAsItIsAndTheEngineConvertsIt()
    {
        Rules rules = new RuleSource().Map<Rules>("7");

        Assert.Equal(TimeSpan.FromDays(7), rules.AsSpan);
        Assert.Equal("7", rules.AsText);
    }

    [Fact]
    public void ASourceWithoutNamesMakesAScalarFromTheItemThroughItsConversions()
    {
        RuleSource source = new();

        Assert.Equal(2007L, source.Map<long>("7"));
        Assert.Equal(3007.0, source.Map<double>("7"));
        Assert.Equal("7", source.Map<string>("7"));
        Assert.Equal(3007m, source.Map<decimal>("7"));
    }
}
