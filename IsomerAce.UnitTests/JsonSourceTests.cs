using System.Data;
using System.Text.Json;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source of one's own where every item is a JSON element and the values are
/// probed for by property name: objects inside objects, arrays, missing
/// properties and JSON nulls. The source is used through its instance and is
/// not registered.
/// </summary>
public sealed class JsonSourceTests
{
    public enum Role
    {
        Guest = 0,
        Admin = 1,
    }

    private sealed class Country
    {
        public string? Name { get; set; }

        public string? Code { get; set; }
    }

    private sealed class Place
    {
        public string? City { get; set; }

        public int Zip { get; set; }

        public Country? Country { get; set; }
    }

    private sealed class Person
    {
        public string? Name { get; set; }

        public int Age { get; set; }

        public long Id { get; set; }

        public decimal Balance { get; set; }

        public double Ratio { get; set; }

        public bool Active { get; set; }

        public Guid Key { get; set; }

        public DateTime Born { get; set; }

        public short Small { get; set; }

        public float Weight { get; set; }

        public Role Role { get; set; }

        public int? Maybe { get; set; }

        public string Nickname { get; set; } = "none";

        public int Level { get; set; } = 5;

        public Place? Home { get; set; }

        public List<string> Tags { get; set; } = [];

        public List<int> Scores { get; set; } = [];

        public int[] Numbers { get; set; } = [];

        public HashSet<int> Lucky { get; set; } = [];

        public Place[] Places { get; set; } = [];

        public IReadOnlyList<Place> Visits { get; set; } = [];

        public List<Place> Stops { get; set; } = [];

        public HashSet<Place> Spots { get; set; } = [];

        public IReadOnlyList<int> Counts { get; set; } = [];
    }

    private sealed record Point(int X, int Y);

    private sealed class Tree
    {
        public string? Label { get; set; }

        public List<Tree> Children { get; set; } = [];

        public Tree? Next { get; set; }
    }

    /// <summary>
    /// Names to look for in an object, compared by what they hold, so that two descriptions
    /// of one property are one value.
    /// </summary>
    private sealed class PropertyNames(IReadOnlyList<string> names) : IEquatable<PropertyNames>
    {
        public IReadOnlyList<string> List => names;

        public bool Equals(PropertyNames? other) => other != null && names.SequenceEqual(other.List);

        public override bool Equals(object? obj) => Equals(obj as PropertyNames);

        public override int GetHashCode() => names[0].GetHashCode();
    }

    private sealed class JsonSource : Source<JsonElement>
    {
        public JsonSource()
        {
            Convert<JsonElement, double>(static element => element.GetDouble());
            Convert<JsonElement, decimal>(static element => element.GetDecimal());
            Convert<JsonElement, long>(static element => element.GetInt64());
            Convert<JsonElement, int>(static element => element.GetInt32());
            Convert<JsonElement, bool>(static element => element.GetBoolean());
            Convert<JsonElement, Guid>(static element => element.GetGuid());
            Convert<JsonElement, DateTime>(static element => element.GetDateTime());
            Convert<JsonElement, string>(static element => element.GetString()!);
            Convert<JsonElement, Role>(static element => Enum.Parse<Role>(element.GetString()!, ignoreCase: true));
            Convert<JsonElement, IEnumerable<JsonElement>>(static element => element.EnumerateArray());
        }

        public override string Description => "the properties of the JSON object";

        public override bool PrefixedValues => false;

        protected override SourceValue<JsonElement>? Find(IReadOnlyList<string> names)
            => Try<PropertyNames, JsonElement>(Property, new PropertyNames(names), $"Property '{Camel(names[0])}'");

        private static bool Property(JsonElement item, PropertyNames names, out JsonElement value)
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in names.List)
                {
                    if (item.TryGetProperty(Camel(name), out value) && value.ValueKind != JsonValueKind.Null)
                    {
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }

        private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static readonly JsonSource Json = new();

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ScalarPropertiesAreReadAsTheTypesTheMembersHave()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""
            {"name":"Ada","age":36,"id":9000000000,"balance":12.5,"ratio":0.25,"active":true,
             "key":"6f9619ff-8b86-d011-b42d-00c04fc964ff","born":"1815-12-10T00:00:00","role":"admin"}
            """)));

        Assert.Equal("Ada", person.Name);
        Assert.Equal(36, person.Age);
        Assert.Equal(9000000000L, person.Id);
        Assert.Equal(12.5m, person.Balance);
        Assert.Equal(0.25, person.Ratio);
        Assert.True(person.Active);
        Assert.Equal(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), person.Key);
        Assert.Equal(new DateTime(1815, 12, 10), person.Born);
        Assert.Equal(Role.Admin, person.Role);
    }

    [Fact]
    public void ShortAndFloatMembersAreReachedThroughAConversionTheEngineContinuesFrom()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"small":7,"weight":1.5}""")));

        Assert.Equal((short)7, person.Small);
        Assert.Equal(1.5f, person.Weight);
    }

    [Fact]
    public void ANullableMemberIsReadAsItsValueTypeOrLeftNull()
    {
        Assert.Equal(4, Mapper<Person>.Map(Json.Item(Parse("""{"maybe":4}"""))).Maybe);
        Assert.Null(Mapper<Person>.Map(Json.Item(Parse("{}"))).Maybe);
    }

    [Fact]
    public void AMissingPropertyLeavesTheMemberAsTheConstructorMadeIt()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"name":"Ada"}""")));

        Assert.Equal("none", person.Nickname);
        Assert.Equal(5, person.Level);
        Assert.Null(person.Home);
        Assert.Empty(person.Tags);
    }

    [Fact]
    public void AJsonNullIsAMissingValue()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"nickname":null,"level":null,"home":null,"tags":null}""")));

        Assert.Equal("none", person.Nickname);
        Assert.Equal(5, person.Level);
        Assert.Null(person.Home);
        Assert.Empty(person.Tags);
    }

    [Fact]
    public void ANestedObjectIsMappedByTheSourcesOwnMethod()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"home":{"city":"London","zip":1234}}""")));

        Assert.NotNull(person.Home);
        Assert.Equal("London", person.Home.City);
        Assert.Equal(1234, person.Home.Zip);
        Assert.Null(person.Home.Country);
    }

    [Fact]
    public void ANestedObjectTwoLevelsDeepIsMapped()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"home":{"city":"Oslo","country":{"name":"Norway","code":"NO"}}}""")));

        Assert.Equal("Oslo", person.Home!.City);
        Assert.Equal("Norway", person.Home.Country!.Name);
        Assert.Equal("NO", person.Home.Country.Code);
    }

    [Fact]
    public void AnArrayOfTextIsAList()
    {
        Assert.Equal(["a", "b", "c"], Mapper<Person>.Map(Json.Item(Parse("""{"tags":["a","b","c"]}"""))).Tags);
    }

    [Fact]
    public void AnArrayOfNumbersIsAListAnArrayAndASetOfInts()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"scores":[3,1,2],"numbers":[7,8],"lucky":[1,1,2],"counts":[5,6]}""")));

        Assert.Equal([3, 1, 2], person.Scores);
        Assert.Equal([7, 8], person.Numbers);
        Assert.Equal([1, 2], person.Lucky.OrderBy(number => number));
        Assert.Equal([5, 6], person.Counts);
    }

    [Fact]
    public void AnArrayOfObjectsIsAnArrayAndAReadOnlyListOfObjects()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""
            {"places":[{"city":"A","zip":1},{"city":"B","zip":2}],"visits":[{"city":"C"},{"city":"D","country":{"code":"DK"}}]}
            """)));

        Assert.Equal(["A", "B"], person.Places.Select(place => place.City));
        Assert.Equal([1, 2], person.Places.Select(place => place.Zip));
        Assert.Equal(["C", "D"], person.Visits.Select(place => place.City));
        Assert.Equal("DK", person.Visits[1].Country!.Code);
    }

    [Fact]
    public void AnArrayOfObjectsIsAListAndASetOfObjects()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""
            {"stops":[{"city":"A","zip":1},{"city":"B","country":{"code":"DK"}}],"spots":[{"city":"C"},{"city":"D","zip":4}]}
            """)));

        Assert.Equal(["A", "B"], person.Stops.Select(place => place.City));
        Assert.Equal([1, 0], person.Stops.Select(place => place.Zip));
        Assert.Equal("DK", person.Stops[1].Country!.Code);
        Assert.Equal(["C", "D"], person.Spots.Select(place => place.City).OrderBy(city => city));
        Assert.Equal(4, person.Spots.Single(place => place.City == "D").Zip);
    }

    [Fact]
    public void AnEmptyArrayIsAnEmptyCollection()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("""{"tags":[],"places":[]}""")));

        Assert.Empty(person.Tags);
        Assert.Empty(person.Places);
    }

    [Fact]
    public void ARecordIsBuiltThroughItsConstructor()
    {
        Assert.Equal(new Point(3, 4), Mapper<Point>.Map(Json.Item(Parse("""{"x":3,"y":4}"""))));
        Assert.Equal(new Point(3, 0), Mapper<Point>.Map(Json.Item(Parse("""{"x":3}"""))));
    }

    [Fact]
    public void ATypeThatContainsItselfIsMappedToTheDepthTheDataHas()
    {
        Tree tree = Mapper<Tree>.Map(Json.Item(Parse("""
            {"label":"root","children":[{"label":"a","children":[{"label":"a1"}]},{"label":"b"}],"next":{"label":"n","next":{"label":"nn"}}}
            """)));

        Assert.Equal("root", tree.Label);
        Assert.Equal(["a", "b"], tree.Children.Select(child => child.Label));
        Assert.Equal("a1", tree.Children[0].Children[0].Label);
        Assert.Empty(tree.Children[1].Children);
        Assert.Equal("n", tree.Next!.Label);
        Assert.Equal("nn", tree.Next.Next!.Label);
        Assert.Null(tree.Next.Next.Next);
    }

    [Fact]
    public void AnItemThatIsASingleValueIsConvertedThroughTheSourcesConversions()
    {
        Assert.Equal(42, Mapper<int>.Map(Json.Item(Parse("42"))));
        Assert.Equal(42L, Mapper<long>.Map(Json.Item(Parse("42"))));
        Assert.Equal("text", Mapper<string>.Map(Json.Item(Parse("\"text\""))));
        Assert.True(Mapper<bool>.Map(Json.Item(Parse("true"))));
        Assert.Equal(Role.Admin, Mapper<Role>.Map(Json.Item(Parse("\"Admin\""))));
        Assert.Equal((short)9, Mapper<short>.Map(Json.Item(Parse("9"))));
    }

    [Fact]
    public void AnItemThatIsAnArrayIsACollectionOfWhatItsElementsMapTo()
    {
        Assert.Equal([1, 2, 3], Mapper<List<int>>.Map(Json.Item(Parse("[1,2,3]"))));
        Assert.Equal(["a"], Mapper<string[]>.Map(Json.Item(Parse("""["a"]"""))));
        Assert.Equal(new Point(1, 2), Mapper<List<Point>>.Map(Json.Item(Parse("""[{"x":1,"y":2}]"""))).Single());
    }

    [Fact]
    public void ManyItemsAreMappedOneByOne()
    {
        JsonElement array = Parse("""[{"x":1,"y":2},{"x":3,"y":4}]""");

        List<Point> points = Mapper<Point>.MapAll(Json.Items(array.EnumerateArray()));

        Assert.Equal([new Point(1, 2), new Point(3, 4)], points);
    }

    [Fact]
    public void AnExistingObjectIsFilledFromAnItem()
    {
        Person person = new() { Name = "keep", Age = 1 };

        Person returned = Mapper<Person>.Map(Json.Item(Parse("""{"age":2,"home":{"city":"Paris"}}""")), person);

        Assert.Same(person, returned);
        Assert.Equal("keep", person.Name);
        Assert.Equal(2, person.Age);
        Assert.Equal("Paris", person.Home!.City);
    }

    [Fact]
    public void AnItemThatIsNotAnObjectHasNoProperties()
    {
        Person person = Mapper<Person>.Map(Json.Item(Parse("[1,2]")));

        Assert.Null(person.Name);
        Assert.Equal(0, person.Age);
    }

    [Fact]
    public void AValueThatCannotBeReadSaysWhichPropertyAndMember()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Person>.Map(Json.Item(Parse("""{"age":"old"}"""))));

        Assert.StartsWith("Property 'age' could not be read into Person.Age (Int32): ", error.Message);
        Assert.EndsWith(error.InnerException!.Message, error.Message);
        Assert.IsType<InvalidOperationException>(error.InnerException);
    }

    [Fact]
    public void AValueThatCannotBeReadInANestedObjectIsReportedOnceByTheNestedMethod()
    {
        DataException error = Assert.Throws<DataException>(
            () => Mapper<Person>.Map(Json.Item(Parse("""{"home":{"city":"X","zip":"many"}}"""))));

        Assert.StartsWith("Property 'zip' could not be read into Place.Zip (Int32): ", error.Message);
        Assert.DoesNotContain("Person.Home", error.Message);
    }

    [Fact]
    public void AValueThatCannotBeReadInAnArrayElementIsReportedByTheElementsMethod()
    {
        DataException error = Assert.Throws<DataException>(
            () => Mapper<Person>.Map(Json.Item(Parse("""{"places":[{"zip":1},{"zip":"two"}]}"""))));

        Assert.StartsWith("Property 'zip' could not be read into Place.Zip (Int32): ", error.Message);
    }

    [Fact]
    public void ManyThreadsMappingAtOnceShareOneCompiledMethodPerTarget()
    {
        JsonSource source = new();
        JsonElement element = Parse("""{"label":"root","children":[{"label":"a"}],"next":{"label":"n"}}""");
        Func<JsonElement, Tree>[] methods = new Func<JsonElement, Tree>[64];

        Parallel.For(0, methods.Length, index =>
        {
            Tree tree = Mapper<Tree>.Map(source.Item(element));

            Assert.Equal("root", tree.Label);
            Assert.Equal("a", tree.Children.Single().Label);
            Assert.Equal("n", tree.Next!.Label);
            methods[index] = source.For<Tree>();
        });

        Assert.All(methods, method => Assert.Same(methods[0], method));
    }
}
