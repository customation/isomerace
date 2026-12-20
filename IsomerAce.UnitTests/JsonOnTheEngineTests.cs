using System.Data;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// What the JSON source gets from the engine's own collection, dictionary and single-value rules: it keeps no
/// code of its own for them, so a type the source converts is read the same as root, element and entry.
/// </summary>
public sealed class JsonOnTheEngineTests
{
    public sealed class Counts
    {
        public Dictionary<string, int> Numbers { get; set; } = [];
    }

    public sealed class Optional
    {
        public Dictionary<string, int?>? Numbers { get; set; }

        public Dictionary<string, string?>? Names { get; set; }

        public Dictionary<string, JsonElement>? Raw { get; set; }
    }

    public sealed class Views
    {
        public IEnumerable<JsonElement>? Items { get; set; }

        public IReadOnlyList<JsonElement>? Listed { get; set; }
    }

    private static DataException Refused(Action read) => Assert.Throws<DataException>(read);

    [Fact]
    public void ANullInADictionaryOfNumbersNamesTheEntry()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Counts>.Map(Json.From("""{"numbers":{"a":1,"b":null}}""")));

        Assert.StartsWith("Property 'numbers' could not be read into Counts.Numbers (Dictionary`2): ", failure.Message);
        Assert.Contains("The entry 'b' could not be read as Int32", failure.Message);

        DataException root = Refused(() => Mapper<Dictionary<string, int>>.Map(Json.From("""{"a":null}""")));
        Assert.StartsWith("The JSON could not be read into Dictionary`2: The entry 'a' could not be read as Int32: ", root.Message);
    }

    [Fact]
    public void ANullInADictionaryOfAValueThatHasANullStaysNull()
    {
        Optional read = Mapper<Optional>.Map(Json.From("""{"numbers":{"a":1,"b":null},"names":{"x":null,"y":"s"},"raw":{"k":null,"m":[1]}}"""))!;

        Assert.Equal(1, read.Numbers!["a"]);
        Assert.Null(read.Numbers["b"]);
        Assert.Null(read.Names!["x"]);
        Assert.Equal("s", read.Names["y"]);
        Assert.Equal(JsonValueKind.Null, read.Raw!["k"].ValueKind);
        Assert.Equal(JsonValueKind.Array, read.Raw["m"].ValueKind);
    }

    [Fact]
    public void ASequenceOfElementsIsAListThatOutlivesTheDocument()
    {
        Views read = Mapper<Views>.Map(Json.From("""{"items":[{"x":1},{"x":2}],"listed":[3,4]}"""))!;

        GC.Collect();

        Assert.IsType<List<JsonElement>>(read.Items);
        Assert.Equal([1, 2], read.Items!.Select(element => element.GetProperty("x").GetInt32()));
        Assert.Equal([1, 2], read.Items!.Select(element => element.GetProperty("x").GetInt32()));
        Assert.Equal([3, 4], read.Listed!.Select(element => element.GetInt32()));
    }

    [Fact]
    public void ASequenceOfElementsWhereNoArrayIsGivenIsRefused()
    {
        Assert.Contains("A JSON array is wanted, and this is a JSON object.", Assert.Throws<DataException>(() => Mapper<Views>.Map(Json.From("""{"items":{"a":1}}"""))).Message);
        Assert.Contains("A JSON array is wanted, and this is a JSON number.", Assert.Throws<DataException>(() => Mapper<IEnumerable<JsonElement>>.Map(Json.From("5"))).Message);
    }

    [Fact]
    public void ADictionaryOfAddressesIsReadFromAnObject()
    {
        Dictionary<string, Uri>? read = Mapper<Dictionary<string, Uri>>.Map(Json.From("""{"a":"http://x.test/a","b":"/rel"}"""));

        Assert.Equal(new Uri("http://x.test/a"), read!["a"]);
        Assert.Equal(new Uri("/rel", UriKind.Relative), read["b"]);
        Assert.Null(Mapper<Dictionary<string, Uri>>.Map(Json.From("""{"a":null}"""))!["a"]);
    }

    [Fact]
    public void AListOfOptionalVersionsKeepsItsNulls()
    {
        List<Version?>? read = Mapper<List<Version?>>.Map(Json.From("""["1.2.3",null,"4.5"]"""));

        Assert.Equal([new Version(1, 2, 3), null, new Version(4, 5)], read);
    }

    [Fact]
    public void AnAddressIsReadAsTheRootAndAsEachElementOfAnArray()
    {
        Assert.Equal(new Uri("http://x.test/"), Mapper<Uri>.Map(Json.From("\"http://x.test/\"")));
        Assert.Equal([new Uri("http://a.test/"), new Uri("http://b.test/")], Mapper<Uri>.MapAll(Json.From("""["http://a.test/","http://b.test/"]""")));
        Assert.Null(Mapper<Uri>.Map(Json.From("null")));
    }

    [Fact]
    public void AnEntryThatCannotBeReadIsNamedByItsKey()
    {
        DataException failure = Refused(() => Mapper<Dictionary<string, Version>>.Map(Json.From("""{"a":"1.2","b":"x"}""")));

        Assert.StartsWith("The JSON could not be read into Dictionary`2: The entry 'b' could not be read as Version: ", failure.Message);
    }

    [Fact]
    public void AnElementThatCannotBeReadIsNamedByItsPlace()
    {
        DataException failure = Refused(() => Mapper<List<Version>>.Map(Json.From("""["1.2","x"]""")));

        Assert.StartsWith("The JSON could not be read into List`1: The element at index 1 could not be read as Version: ", failure.Message);
    }

#if NET
    [Fact]
    public void ADictionaryOfHalfNumbersIsReadAsTheRoot()
    {
        Dictionary<string, Half>? read = Mapper<Dictionary<string, Half>>.Map(Json.From("""{"a":1.5,"b":-2}"""));

        Assert.Equal((Half)1.5, read!["a"]);
        Assert.Equal((Half)(-2), read["b"]);
        Assert.Equal([(Half)1, (Half)2], Mapper<Half[]>.Map(Json.From("[1,2]"))!);
    }
#endif
}
