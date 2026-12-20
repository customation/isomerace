using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Reflection;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source says which members of a target it reads and under which names
/// (<c>Includes</c>, <c>NamesOf</c>). The source here renames and leaves out members by
/// attributes of its own; nothing it says reaches another source or a row.
/// </summary>
public sealed class SourceMemberNameTests
{
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    private sealed class WireAttribute(string name) : Attribute
    {
        public string Name => name;
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    private sealed class HiddenAttribute : Attribute;

    private sealed class Person
    {
        [Wire("full_name")]
        public string? Name { get; set; }

        [Wire("yrs")]
        public int Age;

        [Hidden]
        public string? Secret { get; set; }

        public string? City { get; set; }
    }

    private sealed record Shape([property: Wire("label")] string Name, [property: Hidden] int Sides = 3, int Corners = 4);

    private sealed record NeedsSecret([property: Hidden] int Secret, int Other = 1);

    /// <summary>A parameter that matches no member: it keeps its own name.</summary>
    private sealed class Counter(int count)
    {
        public int Total => count;
    }

    private sealed class Customer
    {
        [Wire("Full")]
        public string? Name { get; set; }

        [Hidden]
        public string? Note { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public Customer? Customer { get; set; }

        [Wire("Ship")]
        public Customer? Delivery { get; set; }

        [Hidden]
        public Customer? Private { get; set; }
    }

    private sealed class Line
    {
        public int Id { get; set; }

        [Wire("Code")]
        public string? Sku { get; set; }
    }

    private sealed class Basket
    {
        [Wire("No")]
        public int Id { get; set; }

        public string? Owner { get; set; }

        [Wire("Rows")]
        public List<Line> Lines { get; set; } = [];

        [Hidden]
        public List<Line> Extra { get; set; } = [];
    }

    private sealed class Unkeyed
    {
        [Hidden]
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Aliased
    {
        [SourceName("first")]
        [Column("second")]
        public string? Value { get; set; }
    }

    private sealed class Row
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    /// <summary>
    /// A bag of text values found by name. It says what <paramref name="includes"/> and
    /// <paramref name="names"/> say, which are the attributes above when not given, and
    /// writes down what it was asked.
    /// </summary>
    private class BagSource(
        string[] keys,
        Func<MemberInfo, bool>? includes = null,
        Func<MemberInfo, IReadOnlyList<string>, IReadOnlyList<string>>? names = null) : Source<Dictionary<string, string>>
    {
        public List<string> Asked { get; } = [];

        public List<string> Looked { get; } = [];

        public List<string[]> Given { get; } = [];

        protected override bool Includes(MemberInfo member)
        {
            Asked.Add($"Includes {member.DeclaringType!.Name}.{member.Name}");
            return includes?.Invoke(member) ?? !member.IsDefined(typeof(HiddenAttribute));
        }

        protected override IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> given)
        {
            Asked.Add($"NamesOf {member.DeclaringType!.Name}.{member.Name}");
            Given.Add([.. given]);

            if (names != null)
            {
                return names(member, given);
            }

            return member.GetCustomAttribute<WireAttribute>() is { } wire ? [wire.Name] : given;
        }

        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> wanted)
        {
            Looked.AddRange(wanted);

            return wanted.FirstOrDefault(name => keys.Contains(name, StringComparer.OrdinalIgnoreCase)) is { } key
                ? Try<string, string>(TryGet, key, $"Field '{key}'")
                : null;
        }
    }

    private static bool TryGet(Dictionary<string, string> item, string key, out string value) => item.TryGetValue(key, out value!);

    private sealed class FoldingBag(params string[] keys) : BagSource(keys)
    {
        public override bool Folds => true;
    }

    private sealed class ListedBag : BagSource
    {
        private readonly string[] _names;

        public ListedBag(params string[] keys)
            : base(keys)
        {
            _names = keys;
        }

        protected override IReadOnlyList<string>? Names => _names;
    }

    /// <summary>A source that overrides neither: the engine's own names.</summary>
    private sealed class PlainBag(params string[] keys) : Source<Dictionary<string, string>>
    {
        public List<string> Looked { get; } = [];

        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> wanted)
        {
            Looked.AddRange(wanted);

            return wanted.FirstOrDefault(name => keys.Contains(name, StringComparer.OrdinalIgnoreCase)) is { } key
                ? Try<string, string>(TryGet, key, $"Field '{key}'")
                : null;
        }
    }

    // ---- Set members

    [Fact]
    public void AMemberIsReadUnderTheNameTheSourceGivesAndNotItsOwn()
    {
        BagSource source = new(["full_name", "Name", "yrs", "Age", "Secret", "City"]);

        Person person = Mapper<Person>.Map(source.Item(new()
        {
            ["full_name"] = "Ada",
            ["Name"] = "wrong",
            ["yrs"] = "36",
            ["Age"] = "1",
            ["Secret"] = "s",
            ["City"] = "Paris",
        }))!;

        Assert.Equal("Ada", person.Name);
        Assert.Equal(36, person.Age);
        Assert.Null(person.Secret);
        Assert.Equal("Paris", person.City);

        // The engine looked for the renamed members under their new names only, and never for the one left out.
        Assert.Contains("full_name", source.Looked);
        Assert.Contains("yrs", source.Looked);
        Assert.DoesNotContain("Name", source.Looked);
        Assert.DoesNotContain("Age", source.Looked);
        Assert.DoesNotContain("Secret", source.Looked);
    }

    [Fact]
    public void AnExistingObjectIsFilledUnderTheNamesToo()
    {
        BagSource source = new(["full_name", "Secret"]);
        Person person = new() { Name = "before", Secret = "kept" };

        Mapper<Person>.Map(source.Item(new Dictionary<string, string> { ["full_name"] = "Ada", ["Secret"] = "s" }), person);

        Assert.Equal("Ada", person.Name);
        Assert.Equal("kept", person.Secret);
    }

    [Fact]
    public void TheSourceIsAskedWhenAMethodIsCompiledAndNotForEachItem()
    {
        BagSource source = new(["full_name", "yrs", "City"]);

        Mapper<Person>.Map(source.Item(new() { ["full_name"] = "Ada", ["yrs"] = "36", ["City"] = "Paris" }));
        int asked = source.Asked.Count;
        Func<Dictionary<string, string>, Person?> map = source.For<Person>();

        for (int i = 0; i < 5; i++)
        {
            map(new() { ["full_name"] = "Ada", ["yrs"] = "36", ["City"] = "Paris" });
        }

        Assert.NotEqual(0, asked);
        Assert.Equal(asked, source.Asked.Count);
        Assert.Contains("Includes Person.Name", source.Asked);
        Assert.Contains("NamesOf Person.Name", source.Asked);
        Assert.Contains("Includes Person.Secret", source.Asked);

        // A member that is left out is not asked about its names.
        Assert.DoesNotContain("NamesOf Person.Secret", source.Asked);
    }

    [Fact]
    public void TheNamesTheEngineHasAreGivenBestFirst()
    {
        BagSource source = new(["first", "second", "Value"]);

        Assert.Equal("1", Mapper<Aliased>.Map(source.Item(new() { ["first"] = "1", ["second"] = "2", ["Value"] = "3" }))!.Value);

        Assert.Contains(source.Given, given => given.SequenceEqual(["first", "second", "Value"]));
    }

    [Fact]
    public void TheValueIsLookedForUnderWhatNamesOfReturnsInThatOrder()
    {
        BagSource source = new(
            ["alpha", "beta", "Value"],
            names: (member, given) => member.Name == "Value" ? ["beta", "alpha", .. given] : given);

        Assert.Equal("b", Mapper<Aliased>.Map(source.Item(new() { ["alpha"] = "a", ["beta"] = "b", ["Value"] = "v" }))!.Value);
        Assert.Contains(source.Given, given => given.SequenceEqual(["first", "second", "Value"]));
    }

    [Fact]
    public void AnEmptyListOfNamesIsTheSameAsLeavingTheMemberOut()
    {
        BagSource source = new(
            ["full_name", "City", "Name"],
            includes: _ => true,
            names: (member, given) => member.Name switch { "City" => [], "Name" => ["full_name"], _ => [.. given] });

        Person person = Mapper<Person>.Map(source.Item(new() { ["full_name"] = "Ada", ["City"] = "Paris", ["Name"] = "x" }))!;

        Assert.Equal("Ada", person.Name);
        Assert.Null(person.City);
    }

    [Fact]
    public void AnIncludesThatSaysYesToEverythingChangesNothing()
    {
        BagSource source = new(["Name", "Age", "Secret", "City"], includes: _ => true, names: (_, given) => given);

        Person person = Mapper<Person>.Map(source.Item(new() { ["Name"] = "Ada", ["Age"] = "36", ["Secret"] = "s", ["City"] = "Paris" }))!;

        Assert.Equal(("Ada", 36, "s", "Paris"), (person.Name, person.Age, person.Secret, person.City));
    }

    // ---- Constructor parameters

    [Fact]
    public void AConstructorParameterThatMatchesAMemberTakesTheNamesOfTheMember()
    {
        BagSource source = new(["label", "Name", "Sides", "Corners"]);

        Shape shape = Mapper<Shape>.Map(source.Item(new() { ["label"] = "tri", ["Name"] = "wrong", ["Sides"] = "9", ["Corners"] = "5" }))!;

        Assert.Equal("tri", shape.Name);

        // Sides is left out: the parameter is missing, and gets what it declares though the item has a value.
        Assert.Equal(3, shape.Sides);
        Assert.Equal(5, shape.Corners);
        Assert.DoesNotContain("Sides", source.Looked);

        // The parameter's own name is not tried either: with no label, the name is missing.
        Assert.Null(Mapper<Shape>.Map(source.Item(new() { ["Name"] = "x" }))!.Name);
    }

    [Fact]
    public void AMissingParameterWithNoDeclaredDefaultMakesTheConstructorUnusable()
    {
        BagSource source = new(["Secret", "Other"]);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<NeedsSecret>.Map(source.Item(new() { ["Secret"] = "1" })));

        Assert.Contains("cannot be built", error.Message);
    }

    [Fact]
    public void AParameterThatMatchesNoMemberKeepsItsNameAndIsNotAskedAbout()
    {
        BagSource source = new(["count"]);

        Assert.Equal(4, Mapper<Counter>.Map(source.Item(new() { ["count"] = "4" }))!.Total);

        Assert.Contains("count", source.Looked);
        Assert.DoesNotContain(source.Asked, asked => asked.EndsWith(".count", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(source.Asked);
    }

    // ---- Nested objects

    [Fact]
    public void ANestedObjectIsBuiltFromValuesWithItsPrefixAndTheNamesTheSourceGives()
    {
        BagSource source = new(["Id", "CustomerFull", "CustomerName", "CustomerNote", "ShipFull", "DeliveryFull", "PrivateFull", "PrivateName"]);

        Order order = Mapper<Order>.Map(source.Item(new()
        {
            ["Id"] = "1",
            ["CustomerFull"] = "Ada",
            ["CustomerName"] = "wrong",
            ["CustomerNote"] = "n",
            ["ShipFull"] = "Bob",
            ["DeliveryFull"] = "wrong",
            ["PrivateFull"] = "p",
            ["PrivateName"] = "p",
        }))!;

        Assert.Equal(1, order.Id);
        Assert.Equal("Ada", order.Customer!.Name);
        Assert.Null(order.Customer.Note);

        // The member is renamed, so its prefix is: Ship, not Delivery.
        Assert.Equal("Bob", order.Delivery!.Name);

        // A member left out is not built, though every one of its values is there.
        Assert.Null(order.Private);
        Assert.DoesNotContain("CustomerName", source.Looked);
        Assert.DoesNotContain("DeliveryFull", source.Looked);
        Assert.DoesNotContain("PrivateFull", source.Looked);
    }

    // ---- Collections that are folded

    [Fact]
    public void ACollectionAndItsElementsAndItsKeyAreFoundUnderTheNamesTheSourceGives()
    {
        FoldingBag source = new("No", "Owner", "RowsId", "RowsCode", "ExtraId", "ExtraSku", "Id", "Lines", "LinesId");

        Dictionary<string, string>[] rows =
        [
            new() { ["No"] = "1", ["Owner"] = "Ada", ["RowsId"] = "10", ["RowsCode"] = "bolt", ["ExtraId"] = "1", ["ExtraSku"] = "x", ["Id"] = "99", ["LinesId"] = "5" },
            new() { ["No"] = "1", ["Owner"] = "Ada", ["RowsId"] = "11", ["RowsCode"] = "nut", ["ExtraId"] = "2", ["ExtraSku"] = "y", ["Id"] = "99", ["LinesId"] = "6" },
            new() { ["No"] = "2", ["Owner"] = "Bob", ["RowsId"] = "12", ["RowsCode"] = "gear", ["ExtraId"] = "3", ["ExtraSku"] = "z", ["Id"] = "98", ["LinesId"] = "7" },
        ];

        foreach (List<Basket> baskets in new[] { Mapper<Basket>.MapAll(source.Items(rows)), [.. Mapper<Basket>.Stream(source.Items(rows))] })
        {
            Assert.Equal(2, baskets.Count);
            Assert.Equal((1, "Ada"), (baskets[0].Id, baskets[0].Owner));
            Assert.Equal(["bolt", "nut"], baskets[0].Lines.Select(line => line.Sku));
            Assert.Equal([10, 11], baskets[0].Lines.Select(line => line.Id));
            Assert.Equal(["gear"], baskets[1].Lines.Select(line => line.Sku));

            // Left out: Extra has values in the item and is left alone.
            Assert.Empty(baskets[0].Extra);
        }
    }

    [Fact]
    public void AKeyMemberThatIsLeftOutLeavesNothingToTellTheObjectsApart()
    {
        FoldingBag source = new("Id", "LinesId");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Unkeyed>.MapAll(source.Items([new() { ["Id"] = "1", ["LinesId"] = "2" }])));

        Assert.Contains("nothing tells one Unkeyed from another", error.Message);
        Assert.Contains("left out", error.Message);
    }

    // ---- What is not asked

    [Fact]
    public void ASingleValueAndATupleAreNotMembersAndAreNotAskedAbout()
    {
        ListedBag source = new("A", "B");

        Assert.Equal(7, Mapper<int>.Map(source.Item(new() { ["A"] = "7", ["B"] = "x" })));
        Assert.Equal((7, "x"), Mapper<(int, string)>.Map(source.Item(new() { ["A"] = "7", ["B"] = "x" })));
        Assert.Empty(source.Asked);
    }

    // ---- What others see

    [Fact]
    public void TwoSourcesOverOneTargetTypeDoNotSeeEachOthersNames()
    {
        BagSource one = new(["a_name", "b_name", "Name", "Id"], names: (member, given) => member.Name == "Name" ? ["a_name"] : given);
        BagSource two = new(["a_name", "b_name", "Name", "Id"], names: (member, given) => member.Name == "Name" ? ["b_name"] : given);
        PlainBag plain = new("a_name", "b_name", "Name", "Id");
        Dictionary<string, string> item = new() { ["a_name"] = "A", ["b_name"] = "B", ["Name"] = "N", ["Id"] = "1" };

        Assert.Equal("A", Mapper<Row>.Map(one.Item(item))!.Name);
        Assert.Equal("B", Mapper<Row>.Map(two.Item(item))!.Name);
        Assert.Equal("N", Mapper<Row>.Map(plain.Item(item))!.Name);
        Assert.Equal("A", Mapper<Row>.Map(one.Item(item))!.Name);
        Assert.Equal("B", Mapper<Row>.Map(two.Item(item))!.Name);
        Assert.Equal("N", Mapper<Row>.Map(plain.Item(item))!.Name);

        Assert.Contains("Name", plain.Looked);
        Assert.DoesNotContain("a_name", plain.Looked);
        Assert.DoesNotContain("b_name", plain.Looked);
    }

    [Fact]
    public void ARowAndAnObjectMappedToTheSameTypeAfterwardsStillUseTheEnginesNames()
    {
        BagSource source = new(["full_name", "yrs", "City"]);
        Mapper<Person>.Map(source.Item(new() { ["full_name"] = "Ada", ["yrs"] = "36", ["City"] = "Paris" }));

        using DataTable table = new();
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Age", typeof(int));
        table.Columns.Add("Secret", typeof(string));
        table.Columns.Add("full_name", typeof(string));
        table.Rows.Add("row", 5, "kept", "ignored");

        Person fromRow = Mapper<Person>.MapAll(table).Single();

        Assert.Equal(("row", 5, "kept"), (fromRow.Name, fromRow.Age, fromRow.Secret));

        Person fromDictionary = Mapper<Person>.Map<Dictionary<string, object?>>(new() { ["Name"] = "dict", ["Secret"] = "s", ["full_name"] = "no" })!;

        Assert.Equal(("dict", "s"), (fromDictionary.Name, fromDictionary.Secret));

        // And the source itself still answers as it did.
        Assert.Equal("Ada", Mapper<Person>.Map(source.Item(new() { ["full_name"] = "Ada" }))!.Name);
    }

    [Fact]
    public void ASourceThatOverridesNothingLooksForTheEnginesNamesAndIsNeverAsked()
    {
        PlainBag source = new("Name", "Age", "Secret", "City", "full_name");

        Person person = Mapper<Person>.Map(source.Item(new() { ["Name"] = "Ada", ["Age"] = "36", ["Secret"] = "s", ["City"] = "Paris", ["full_name"] = "no" }))!;

        Assert.Equal(("Ada", 36, "s", "Paris"), (person.Name, person.Age, person.Secret, person.City));
        Assert.DoesNotContain("full_name", source.Looked);
    }
}
