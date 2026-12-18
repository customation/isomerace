using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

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
        Person person = Source.Read<Person>("""
            {"name":"Ada","home":{"city":"Oslo","zip":150,"country":{"name":"Norway","code":"NO"}}}
            """)!;

        Assert.Equal("Oslo", person.Home!.City);
        Assert.Equal(150, person.Home.Zip);
        Assert.Equal("Norway", person.Home.Country!.Name);
        Assert.Equal("NO", person.Home.Country.Code);
    }

    [Fact]
    public void AnArrayIsAListAnArrayASetAndAReadOnlyList()
    {
        Person person = Source.Read<Person>("""
            {"tags":["a","b"],"scores":[3,1,2],"numbers":[7,8],"lucky":[1,1,2],
             "places":[{"city":"A","zip":1},{"city":"B"}],"visits":[{"city":"C"}],"stops":[{"city":"D","country":{"code":"DK"}}]}
            """)!;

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
        Person person = Source.Read<Person>("""{"grid":[[1,2],[],[3]],"rows":[["a"],["b","c"]]}""")!;

        Assert.Equal([[1, 2], [], [3]], person.Grid);
        Assert.Equal(2, person.Rows.Length);
        Assert.Equal(["b", "c"], person.Rows[1]);
    }

    [Fact]
    public void AnEmptyArrayIsAnEmptyCollectionAndANullOneLeavesTheMemberAsItWas()
    {
        Person empty = Source.Read<Person>("""{"tags":[],"places":[],"lucky":[]}""")!;
        Person nulls = Source.Read<Person>("""{"tags":null,"places":null,"lucky":null}""")!;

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
        Tree tree = Source.Read<Tree>("""
            {"label":"root","children":[{"label":"a","children":[{"label":"a1"}]},{"label":"b"}],"next":{"label":"n","next":{"label":"nn"}}}
            """)!;

        Assert.Equal(["a", "b"], tree.Children.Select(child => child.Label));
        Assert.Equal("a1", tree.Children[0].Children[0].Label);
        Assert.Equal("nn", tree.Next!.Next!.Label);
        Assert.Null(tree.Next.Next.Next);
    }

    [Fact]
    public void ADictionaryMemberIsReadFromAnObjectWithEachPropertyAnEntry()
    {
        Dictionaries read = Source.Read<Dictionaries>("""
            {"counts":{"a":1,"B":2},"texts":{"k":"v"},"places":{"home":{"city":"Oslo","zip":1}},"colors":{"x":"green","y":3},
             "lists":{"l":[1,2],"m":[]},"nested":{"o":{"i":1}},"maybes":{"p":1,"q":null}}
            """)!;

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
        Dictionaries read = Source.Read<Dictionaries>("""{"counts":{"FirstKey":1,"second_key":2}}""")!;

        Assert.Equal(["FirstKey", "second_key"], read.Counts.Keys);
    }

    [Fact]
    public void ADictionaryOfADictionaryOfItsOwnKindIsReadToTheDepthTheDataHas()
    {
        Dictionaries read = Source.Read<Dictionaries>("""
            {"branches":{"a":{"label":"A","leaves":{"b":{"label":"B","leaves":{"c":{"label":"C"}}}}}}}
            """)!;

        Assert.Equal("A", read.Branches["a"].Label);
        Assert.Equal("B", read.Branches["a"].Leaves["b"].Label);
        Assert.Equal("C", read.Branches["a"].Leaves["b"].Leaves["c"].Label);
    }

    [Fact]
    public void AnEmptyObjectIsAnEmptyDictionaryAndANullOneIsLeftAlone()
    {
        Assert.Empty(Source.Read<Dictionaries>("""{"counts":{}}""")!.Counts);
        Assert.Empty(Source.Read<Dictionaries>("""{"counts":null}""")!.Counts);
    }

    [Fact]
    public void ADictionaryRepeatingAKeyKeepsTheLastValue()
    {
        Assert.Equal(2, Source.Read<Dictionaries>("""{"counts":{"a":1,"a":2}}""")!.Counts["a"]);
    }

    [Fact]
    public void ADictionaryIsTheRootOfADocumentToo()
    {
        Dictionary<string, int> read = Source.Read<Dictionary<string, int>>("""{"a":1,"b":2}""")!;

        Assert.Equal(2, read["b"]);
        Assert.Equal(["x"], Source.Read<Dictionary<string, List<string>>>("""{"k":["x"]}""")!["k"]);
    }

    [Fact]
    public void DictionaryValuesThatAreElementsOrObjectsAreClonedAndTheirNullIsKept()
    {
        Dictionaries read = Source.Read<Dictionaries>("""{"elements":{"e":{"a":[1,2]},"n":null},"objects":{"o":[1],"n":null}}""")!;

        Assert.Equal(2, read.Elements["e"].GetProperty("a")[1].GetInt32());
        Assert.Equal(JsonValueKind.Null, read.Elements["n"].ValueKind);
        Assert.Equal(1, ((JsonElement)read.Objects["o"]!)[0].GetInt32());
        Assert.Null(read.Objects["n"]);
    }

    [Fact]
    public void AJsonElementAndAnObjectMemberGetAnElementThatOutlivesTheDocument()
    {
        Raw read = Source.Read<Raw>("""{"element":{"a":[1,{"b":"deep"}]},"anything":"text","maybe":[true]}""")!;

        GC.Collect();

        Assert.Equal("deep", read.Element.GetProperty("a")[1].GetProperty("b").GetString());
        Assert.Equal("text", ((JsonElement)read.Anything!).GetString());
        Assert.True(read.Maybe!.Value[0].GetBoolean());
    }

    [Fact]
    public void AJsonElementMemberThatIsMissingOrNullIsLeftAsItWas()
    {
        Assert.Equal(JsonValueKind.Undefined, Source.Read<Raw>("{}")!.Element.ValueKind);
        Assert.Equal(JsonValueKind.Undefined, Source.Read<Raw>("""{"element":null}""")!.Element.ValueKind);
        Assert.Null(Source.Read<Raw>("""{"anything":null}""")!.Anything);
        Assert.Null(Source.Read<Raw>("{}")!.Maybe);
    }

    [Fact]
    public void CollectionsOfElementsAndObjectsAreClonedToo()
    {
        Raw read = Source.Read<Raw>("""
            {"elements":[{"a":1},[2]],"array":["x",null],"objects":[1,null,{"k":"v"}],"readOnly":[3]}
            """)!;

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
        Assert.Equal(Color.Blue, Source.Read<Enums>("""{"color":3}""")!.Color);
        Assert.Equal(Color.Green, Source.Read<Enums>("""{"color":"Green"}""")!.Color);
        Assert.Equal(Color.Green, Source.Read<Enums>("""{"color":"green"}""")!.Color);
        Assert.Equal(Color.Green, Source.Read<Enums>("""{"color":"GREEN"}""")!.Color);
    }

    [Fact]
    public void AnEnumNumberThatIsNoMemberIsStillItsNumber()
    {
        Assert.Equal((Color)42, Source.Read<Enums>("""{"color":42}""")!.Color);
    }

    [Fact]
    public void AnEnumOverAnotherTypeIsReadAsThatType()
    {
        Enums read = Source.Read<Enums>("""{"small":200,"wide":-5000000000}""")!;

        Assert.Equal(Small.Many, read.Small);
        Assert.Equal(Wide.Low, read.Wide);
        Assert.Equal(Wide.High, Source.Read<Enums>("""{"wide":"high"}""")!.Wide);
    }

    [Fact]
    public void ANullableEnumIsItsValueOrNull()
    {
        Assert.Equal(Color.Red, Source.Read<Enums>("""{"maybe":"red"}""")!.Maybe);
        Assert.Equal(Color.Blue, Source.Read<Enums>("""{"maybe":3}""")!.Maybe);
        Assert.Null(Source.Read<Enums>("""{"maybe":null}""")!.Maybe);
        Assert.Null(Source.Read<Enums>("{}")!.Maybe);
    }

    [Fact]
    public void AFlagsEnumIsItsNumberOrAListOfNames()
    {
        Assert.Equal(Rights.Read | Rights.Execute, Source.Read<Enums>("""{"rights":5}""")!.Rights);
        Assert.Equal(Rights.Read | Rights.Write, Source.Read<Enums>("""{"rights":"read, WRITE"}""")!.Rights);
        Assert.Equal(Rights.None, Source.Read<Enums>("""{"rights":0}""")!.Rights);
    }

    [Fact]
    public void AnArrayOfEnumsIsAListOfEnums()
    {
        Assert.Equal([Color.Red, Color.Blue, Color.Green], Source.Read<Enums>("""{"colors":["red",3,"Green"]}""")!.Colors);
    }

    [Fact]
    public void AnEnumIsTheRootOfADocumentToo()
    {
        Assert.Equal(Color.Green, Source.Read<Color>("\"green\""));
        Assert.Equal(Color.Blue, Source.Read<Color>("3"));
        Assert.Equal([Color.Red, Color.Green], Source.Read<List<Color>>("""["red","green"]"""));
    }

    [Fact]
    public void ARootThatIsAListOrAnArrayIsReadAsOne()
    {
        Assert.Equal([1, 2, 3], Source.Read<List<int>>("[1,2,3]"));
        Assert.Equal(["a", "b"], Source.Read<string[]>("""["a","b"]""")!);
        Assert.Equal(["A", "B"], Source.Read<List<Place>>("""[{"city":"A"},{"city":"B"}]""")!.Select(place => place.City));
        Assert.Equal([[1], [2, 3]], Source.Read<int[][]>("[[1],[2,3]]"));
        Assert.Empty(Source.Read<List<int>>("[]")!);
    }

    [Fact]
    public void ARootThatIsASingleValueIsReadAsIt()
    {
        Assert.Equal(5, Source.Read<int>("5"));
        Assert.Equal("text", Source.Read<string>("\"text\""));
        Assert.Equal(1.5m, Source.Read<decimal>("1.5"));
        Assert.True(Source.Read<bool>("true"));
        Assert.Equal(7, Source.Read<int?>("7"));
        Assert.Equal(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), Source.Read<Guid>("\"6f9619ff-8b86-d011-b42d-00c04fc964ff\""));
    }

    [Fact]
    public void ARootThatIsAnElementOrAnObjectIsCloned()
    {
        JsonElement element = Source.Read<JsonElement>("""{"a":[1,2]}""");
        object? boxed = Source.Read<object>("""[true]""");

        GC.Collect();

        Assert.Equal(2, element.GetProperty("a")[1].GetInt32());
        Assert.True(((JsonElement)boxed!)[0].GetBoolean());
    }

    [Fact]
    public void ARootThatIsAnArrayOfElementsIsClonedElementByElement()
    {
        List<JsonElement> elements = Source.ReadAll<JsonElement>("""[{"a":1},[2],"x"]""");

        GC.Collect();

        Assert.Equal(1, elements[0].GetProperty("a").GetInt32());
        Assert.Equal(2, elements[1][0].GetInt32());
        Assert.Equal("x", elements[2].GetString());
        Assert.Equal(["x"], Source.ReadAll<object>("""["x"]""").Select(item => ((JsonElement)item).GetString()));
    }
}
