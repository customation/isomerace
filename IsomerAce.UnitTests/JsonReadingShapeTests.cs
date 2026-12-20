using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>Reading nested objects, collections, dictionaries, raw elements and enums through the library's JSON source.</summary>
public sealed class JsonReadingShapeTests
{
    private static readonly JsonSource Source = new();

    public enum Color
    {
        Red = 1,
        Green = 2,
        Blue = 3,
    }

    public enum Small : byte
    {
        None = 0,
        Many = 200,
    }

    public enum Wide : long
    {
        Low = -5_000_000_000,
        High = 5_000_000_000,
    }

    [Flags]
    public enum Rights
    {
        None = 0,
        Read = 1,
        Write = 2,
        Execute = 4,
    }

    public sealed class Country
    {
        public string? Name { get; set; }

        public string? Code { get; set; }
    }

    public sealed class Place
    {
        public string? City { get; set; }

        public int Zip { get; set; }

        public Country? Country { get; set; }
    }

    public sealed class Person
    {
        public string? Name { get; set; }

        public Place? Home { get; set; }

        public List<string> Tags { get; set; } = [];

        public List<int> Scores { get; set; } = [];

        public int[] Numbers { get; set; } = [];

        public HashSet<int> Lucky { get; set; } = [];

        public Place[] Places { get; set; } = [];

        public IReadOnlyList<Place> Visits { get; set; } = [];

        public List<Place> Stops { get; set; } = [];

        public List<List<int>> Grid { get; set; } = [];

        public string[][] Rows { get; set; } = [];
    }

    public sealed class Tree
    {
        public string? Label { get; set; }

        public List<Tree> Children { get; set; } = [];

        public Tree? Next { get; set; }
    }

    public sealed class Dictionaries
    {
        public Dictionary<string, int> Counts { get; set; } = [];

        public IDictionary<string, string> Texts { get; set; } = new Dictionary<string, string>();

        public IReadOnlyDictionary<string, Place> Places { get; set; } = new Dictionary<string, Place>();

        public Dictionary<string, Color> Colors { get; set; } = [];

        public Dictionary<string, List<int>> Lists { get; set; } = [];

        public Dictionary<string, Dictionary<string, int>> Nested { get; set; } = [];

        public Dictionary<string, JsonElement> Elements { get; set; } = [];

        public Dictionary<string, object?> Objects { get; set; } = [];

        public Dictionary<string, int?> Maybes { get; set; } = [];

        public Dictionary<string, Branch> Branches { get; set; } = [];
    }

    public sealed class Branch
    {
        public string? Label { get; set; }

        public Dictionary<string, Branch> Leaves { get; set; } = [];
    }

    public sealed class Raw
    {
        public JsonElement Element { get; set; }

        public object? Anything { get; set; }

        public JsonElement? Maybe { get; set; }

        public List<JsonElement> Elements { get; set; } = [];

        public JsonElement[] Array { get; set; } = [];

        public List<object?> Objects { get; set; } = [];

        public IReadOnlyList<JsonElement> ReadOnly { get; set; } = [];
    }

    public sealed class Enums
    {
        public Color Color { get; set; }

        public Color? Maybe { get; set; }

        public Rights Rights { get; set; }

        public Small Small { get; set; }

        public Wide Wide { get; set; }

        public List<Color> Colors { get; set; } = [];
    }

    [Fact]
    public void AnObjectIsReadThreeLevelsDeep()
    {
        Person person = Mapper<Person>.Map(Json.From("""
            {"name":"Ada","home":{"city":"Oslo","zip":150,"country":{"name":"Norway","code":"NO"}}}
            """, Source))!;

        Assert.Equal("Oslo", person.Home!.City);
        Assert.Equal(150, person.Home.Zip);
        Assert.Equal("Norway", person.Home.Country!.Name);
        Assert.Equal("NO", person.Home.Country.Code);
    }

    [Fact]
    public void AnArrayIsAListAnArrayASetAndAReadOnlyList()
    {
        Person person = Mapper<Person>.Map(Json.From("""
            {"tags":["a","b"],"scores":[3,1,2],"numbers":[7,8],"lucky":[1,1,2],
             "places":[{"city":"A","zip":1},{"city":"B"}],"visits":[{"city":"C"}],"stops":[{"city":"D","country":{"code":"DK"}}]}
            """, Source))!;

        Assert.Equal(["a", "b"], person.Tags);
        Assert.Equal([3, 1, 2], person.Scores);
        Assert.Equal([7, 8], person.Numbers);
        Assert.Equal([1, 2], person.Lucky.OrderBy(number => number));
        Assert.Equal(["A", "B"], person.Places.Select(place => place.City));
        Assert.Equal([1, 0], person.Places.Select(place => place.Zip));
        Assert.Equal(["C"], person.Visits.Select(place => place.City));
        Assert.Equal("DK", person.Stops[0].Country!.Code);
    }

    [Fact]
    public void ArraysOfArraysAreNestedCollections()
    {
        Person person = Mapper<Person>.Map(Json.From("""{"grid":[[1,2],[],[3]],"rows":[["a"],["b","c"]]}""", Source))!;

        Assert.Equal([[1, 2], [], [3]], person.Grid);
        Assert.Equal(2, person.Rows.Length);
        Assert.Equal(["b", "c"], person.Rows[1]);
    }

    [Fact]
    public void AnEmptyArrayIsAnEmptyCollectionAndANullOneLeavesTheMemberAsItWas()
    {
        Person empty = Mapper<Person>.Map(Json.From("""{"tags":[],"places":[],"lucky":[]}""", Source))!;
        Person nulls = Mapper<Person>.Map(Json.From("""{"tags":null,"places":null,"lucky":null}""", Source))!;

        Assert.Empty(empty.Tags);
        Assert.Empty(empty.Places);
        Assert.Empty(empty.Lucky);
        Assert.Empty(nulls.Tags);
        Assert.Empty(nulls.Places);
        Assert.Empty(nulls.Lucky);
    }

    [Fact]
    public void ATypeThatContainsItselfIsReadToTheDepthTheDataHas()
    {
        Tree tree = Mapper<Tree>.Map(Json.From("""
            {"label":"root","children":[{"label":"a","children":[{"label":"a1"}]},{"label":"b"}],"next":{"label":"n","next":{"label":"nn"}}}
            """, Source))!;

        Assert.Equal(["a", "b"], tree.Children.Select(child => child.Label));
        Assert.Equal("a1", tree.Children[0].Children[0].Label);
        Assert.Equal("nn", tree.Next!.Next!.Label);
        Assert.Null(tree.Next.Next.Next);
    }

    [Fact]
    public void ADictionaryMemberIsReadFromAnObjectWithEachPropertyAnEntry()
    {
        Dictionaries read = Mapper<Dictionaries>.Map(Json.From("""
            {"counts":{"a":1,"B":2},"texts":{"k":"v"},"places":{"home":{"city":"Oslo","zip":1}},"colors":{"x":"green","y":3},
             "lists":{"l":[1,2],"m":[]},"nested":{"o":{"i":1}},"maybes":{"p":1,"q":null}}
            """, Source))!;

        Assert.Equal(new Dictionary<string, int> { ["a"] = 1, ["B"] = 2 }, read.Counts);
        Assert.Equal("v", read.Texts["k"]);
        Assert.Equal("Oslo", read.Places["home"].City);
        Assert.Equal(Color.Green, read.Colors["x"]);
        Assert.Equal(Color.Blue, read.Colors["y"]);
        Assert.Equal([1, 2], read.Lists["l"]);
        Assert.Empty(read.Lists["m"]);
        Assert.Equal(1, read.Nested["o"]["i"]);
        Assert.Equal(1, read.Maybes["p"]);
        Assert.Null(read.Maybes["q"]);
    }

    [Fact]
    public void ADictionaryKeyIsThePropertyNameAsItIsNotAsThePolicyNamesIt()
    {
        Dictionaries read = Mapper<Dictionaries>.Map(Json.From("""{"counts":{"FirstKey":1,"second_key":2}}""", Source))!;

        Assert.Equal(["FirstKey", "second_key"], read.Counts.Keys);
    }

    [Fact]
    public void ADictionaryOfADictionaryOfItsOwnKindIsReadToTheDepthTheDataHas()
    {
        Dictionaries read = Mapper<Dictionaries>.Map(Json.From("""
            {"branches":{"a":{"label":"A","leaves":{"b":{"label":"B","leaves":{"c":{"label":"C"}}}}}}}
            """, Source))!;

        Assert.Equal("A", read.Branches["a"].Label);
        Assert.Equal("B", read.Branches["a"].Leaves["b"].Label);
        Assert.Equal("C", read.Branches["a"].Leaves["b"].Leaves["c"].Label);
    }

    [Fact]
    public void AnEmptyObjectIsAnEmptyDictionaryAndANullOneIsLeftAlone()
    {
        Assert.Empty(Mapper<Dictionaries>.Map(Json.From("""{"counts":{}}""", Source))!.Counts);
        Assert.Empty(Mapper<Dictionaries>.Map(Json.From("""{"counts":null}""", Source))!.Counts);
    }

    [Fact]
    public void ADictionaryRepeatingAKeyKeepsTheLastValue()
    {
        Assert.Equal(2, Mapper<Dictionaries>.Map(Json.From("""{"counts":{"a":1,"a":2}}""", Source))!.Counts["a"]);
    }

    [Fact]
    public void ADictionaryIsTheRootOfADocumentToo()
    {
        Dictionary<string, int> read = Mapper<Dictionary<string, int>>.Map(Json.From("""{"a":1,"b":2}""", Source))!;

        Assert.Equal(2, read["b"]);
        Assert.Equal(["x"], Mapper<Dictionary<string, List<string>>>.Map(Json.From("""{"k":["x"]}""", Source))!["k"]);
    }

    [Fact]
    public void DictionaryValuesThatAreElementsOrObjectsAreClonedAndTheirNullIsKept()
    {
        Dictionaries read = Mapper<Dictionaries>.Map(Json.From("""{"elements":{"e":{"a":[1,2]},"n":null},"objects":{"o":[1],"n":null}}""", Source))!;

        Assert.Equal(2, read.Elements["e"].GetProperty("a")[1].GetInt32());
        Assert.Equal(JsonValueKind.Null, read.Elements["n"].ValueKind);
        Assert.Equal(1, ((JsonElement)read.Objects["o"]!)[0].GetInt32());
        Assert.Null(read.Objects["n"]);
    }

    [Fact]
    public void AJsonElementAndAnObjectMemberGetAnElementThatOutlivesTheDocument()
    {
        Raw read = Mapper<Raw>.Map(Json.From("""{"element":{"a":[1,{"b":"deep"}]},"anything":"text","maybe":[true]}""", Source))!;

        GC.Collect();

        Assert.Equal("deep", read.Element.GetProperty("a")[1].GetProperty("b").GetString());
        Assert.Equal("text", ((JsonElement)read.Anything!).GetString());
        Assert.True(read.Maybe!.Value[0].GetBoolean());
    }

    [Fact]
    public void AJsonElementMemberThatIsMissingOrNullIsLeftAsItWas()
    {
        Assert.Equal(JsonValueKind.Undefined, Mapper<Raw>.Map(Json.From("{}", Source))!.Element.ValueKind);
        Assert.Equal(JsonValueKind.Undefined, Mapper<Raw>.Map(Json.From("""{"element":null}""", Source))!.Element.ValueKind);
        Assert.Null(Mapper<Raw>.Map(Json.From("""{"anything":null}""", Source))!.Anything);
        Assert.Null(Mapper<Raw>.Map(Json.From("{}", Source))!.Maybe);
    }

    [Fact]
    public void CollectionsOfElementsAndObjectsAreClonedToo()
    {
        Raw read = Mapper<Raw>.Map(Json.From("""
            {"elements":[{"a":1},[2]],"array":["x",null],"objects":[1,null,{"k":"v"}],"readOnly":[3]}
            """, Source))!;

        GC.Collect();

        Assert.Equal(1, read.Elements[0].GetProperty("a").GetInt32());
        Assert.Equal(2, read.Elements[1][0].GetInt32());
        Assert.Equal("x", read.Array[0].GetString());
        Assert.Equal(JsonValueKind.Null, read.Array[1].ValueKind);
        Assert.Equal(1, ((JsonElement)read.Objects[0]!).GetInt32());
        Assert.Null(read.Objects[1]);
        Assert.Equal("v", ((JsonElement)read.Objects[2]!).GetProperty("k").GetString());
        Assert.Equal(3, read.ReadOnly[0].GetInt32());
    }

    [Fact]
    public void AnEnumIsItsNumberOrItsNameInAnyCase()
    {
        Assert.Equal(Color.Blue, Mapper<Enums>.Map(Json.From("""{"color":3}""", Source))!.Color);
        Assert.Equal(Color.Green, Mapper<Enums>.Map(Json.From("""{"color":"Green"}""", Source))!.Color);
        Assert.Equal(Color.Green, Mapper<Enums>.Map(Json.From("""{"color":"green"}""", Source))!.Color);
        Assert.Equal(Color.Green, Mapper<Enums>.Map(Json.From("""{"color":"GREEN"}""", Source))!.Color);
    }

    [Fact]
    public void AnEnumNumberThatIsNoMemberIsStillItsNumber()
    {
        Assert.Equal((Color)42, Mapper<Enums>.Map(Json.From("""{"color":42}""", Source))!.Color);
    }

    [Fact]
    public void AnEnumOverAnotherTypeIsReadAsThatType()
    {
        Enums read = Mapper<Enums>.Map(Json.From("""{"small":200,"wide":-5000000000}""", Source))!;

        Assert.Equal(Small.Many, read.Small);
        Assert.Equal(Wide.Low, read.Wide);
        Assert.Equal(Wide.High, Mapper<Enums>.Map(Json.From("""{"wide":"high"}""", Source))!.Wide);
    }

    [Fact]
    public void ANullableEnumIsItsValueOrNull()
    {
        Assert.Equal(Color.Red, Mapper<Enums>.Map(Json.From("""{"maybe":"red"}""", Source))!.Maybe);
        Assert.Equal(Color.Blue, Mapper<Enums>.Map(Json.From("""{"maybe":3}""", Source))!.Maybe);
        Assert.Null(Mapper<Enums>.Map(Json.From("""{"maybe":null}""", Source))!.Maybe);
        Assert.Null(Mapper<Enums>.Map(Json.From("{}", Source))!.Maybe);
    }

    [Fact]
    public void AFlagsEnumIsItsNumberOrAListOfNames()
    {
        Assert.Equal(Rights.Read | Rights.Execute, Mapper<Enums>.Map(Json.From("""{"rights":5}""", Source))!.Rights);
        Assert.Equal(Rights.Read | Rights.Write, Mapper<Enums>.Map(Json.From("""{"rights":"read, WRITE"}""", Source))!.Rights);
        Assert.Equal(Rights.None, Mapper<Enums>.Map(Json.From("""{"rights":0}""", Source))!.Rights);
    }

    [Fact]
    public void AnArrayOfEnumsIsAListOfEnums()
    {
        Assert.Equal([Color.Red, Color.Blue, Color.Green], Mapper<Enums>.Map(Json.From("""{"colors":["red",3,"Green"]}""", Source))!.Colors);
    }

    [Fact]
    public void AnEnumIsTheRootOfADocumentToo()
    {
        Assert.Equal(Color.Green, Mapper<Color>.Map(Json.From("\"green\"", Source)));
        Assert.Equal(Color.Blue, Mapper<Color>.Map(Json.From("3", Source)));
        Assert.Equal([Color.Red, Color.Green], Mapper<List<Color>>.Map(Json.From("""["red","green"]""", Source)));
    }

    [Fact]
    public void ARootThatIsAListOrAnArrayIsReadAsOne()
    {
        Assert.Equal([1, 2, 3], Mapper<List<int>>.Map(Json.From("[1,2,3]", Source)));
        Assert.Equal(["a", "b"], Mapper<string[]>.Map(Json.From("""["a","b"]""", Source))!);
        Assert.Equal(["A", "B"], Mapper<List<Place>>.Map(Json.From("""[{"city":"A"},{"city":"B"}]""", Source))!.Select(place => place.City));
        Assert.Equal([[1], [2, 3]], Mapper<int[][]>.Map(Json.From("[[1],[2,3]]", Source)));
        Assert.Empty(Mapper<List<int>>.Map(Json.From("[]", Source))!);
    }

    [Fact]
    public void ARootThatIsASingleValueIsReadAsIt()
    {
        Assert.Equal(5, Mapper<int>.Map(Json.From("5", Source)));
        Assert.Equal("text", Mapper<string>.Map(Json.From("\"text\"", Source)));
        Assert.Equal(1.5m, Mapper<decimal>.Map(Json.From("1.5", Source)));
        Assert.True(Mapper<bool>.Map(Json.From("true", Source)));
        Assert.Equal(7, Mapper<int?>.Map(Json.From("7", Source)));
        Assert.Equal(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), Mapper<Guid>.Map(Json.From("\"6f9619ff-8b86-d011-b42d-00c04fc964ff\"", Source)));
    }

    [Fact]
    public void ARootThatIsAnElementOrAnObjectIsCloned()
    {
        JsonElement element = Mapper<JsonElement>.Map(Json.From("""{"a":[1,2]}""", Source));
        object? boxed = Mapper<object>.Map(Json.From("""[true]""", Source));

        GC.Collect();

        Assert.Equal(2, element.GetProperty("a")[1].GetInt32());
        Assert.True(((JsonElement)boxed!)[0].GetBoolean());
    }

    [Fact]
    public void ARootThatIsAnArrayOfElementsIsClonedElementByElement()
    {
        List<JsonElement> elements = Mapper<JsonElement>.MapAll(Json.From("""[{"a":1},[2],"x"]""", Source));

        GC.Collect();

        Assert.Equal(1, elements[0].GetProperty("a").GetInt32());
        Assert.Equal(2, elements[1][0].GetInt32());
        Assert.Equal("x", elements[2].GetString());
        Assert.Equal(["x"], Mapper<object>.MapAll(Json.From("""["x"]""", Source)).Select(item => ((JsonElement)item).GetString()));
    }
}
