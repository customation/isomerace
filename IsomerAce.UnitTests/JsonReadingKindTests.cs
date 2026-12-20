using System.Data;
using System.Numerics;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// What the library's JSON source does with a value that is not of the kind its place wants, with null elements,
/// with elements that have to outlive their document, and with the types that have no conversion of their own.
/// </summary>
public sealed class JsonReadingKindTests
{
    private static readonly JsonSource Source = new();

    public sealed class Rec
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    public sealed class Cyc
    {
        public string? Id { get; set; }

        public Cyc? Next { get; set; }

        public List<Cyc> Many { get; set; } = [];
    }

    public struct Pt
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    public sealed class Holder
    {
        public Rec? Rec { get; set; }

        public Pt Pt { get; set; }

        public Pt? MaybePt { get; set; }
    }

    public sealed class Lists
    {
        public List<int> L { get; set; } = [];

        public int[] A { get; set; } = [];

        public HashSet<string> S { get; set; } = [];

        public List<Rec> Recs { get; set; } = [];

        public Rec[] RecArray { get; set; } = [];

        public Dictionary<string, Rec?> ByName { get; set; } = [];

        public List<Dictionary<string, int>> Maps { get; set; } = [];

        public List<List<int>?> Rows { get; set; } = [];
    }

    public sealed class Views
    {
        public IEnumerable<JsonElement>? E { get; set; }

        public HashSet<JsonElement>? H { get; set; }

        public HashSet<object?>? HO { get; set; }

        public List<JsonElement?>? Maybes { get; set; }

        public JsonElement? One { get; set; }

        public IReadOnlyList<JsonElement>? Read { get; set; }

        public ISet<JsonElement>? Set { get; set; }
    }

    public sealed class Rare
    {
        public Uri? Address { get; set; }

        public Version? Release { get; set; }

#if NET
        public Half Half { get; set; }

        public Int128 Wide { get; set; }

        public UInt128 UnsignedWide { get; set; }
#endif
        public BigInteger Big { get; set; }

        public List<Uri>? Addresses { get; set; }

        public Dictionary<string, Version>? Releases { get; set; }

        public BigInteger[]? Bigs { get; set; }
    }

    public sealed class Box<T>
    {
        public T? V { get; set; }
    }

    public sealed class Constructed(int a, string b = "dflt", int c = 7)
    {
        public int A => a;

        public string B => b;

        public int C => c;
    }

    private static DataException Failure(Action read) => Assert.Throws<DataException>(read);

    [Theory]
    [InlineData("""{"id":"a","next":5}""", "number")]
    [InlineData("""{"id":"a","next":"x"}""", "string")]
    [InlineData("""{"id":"a","next":[1]}""", "array")]
    [InlineData("""{"id":"a","next":true}""", "boolean")]
    [InlineData("""{"id":"a","next":false}""", "boolean")]
    public void AnObjectIsRefusedWhereAnotherKindOfValueIsFound(string json, string kind)
    {
        DataException failure = Failure(() => Mapper<Cyc>.Map(Json.From(json, Source)));

        Assert.Contains($"A JSON object is wanted, and this is a JSON {kind}.", failure.Message);
        Assert.StartsWith("Property '", failure.Message);
        Assert.Contains("Cyc.", failure.Message);
    }

    [Fact]
    public void AStructMemberOfTheWrongKindIsRefused()
    {
        Assert.Contains("A JSON object is wanted", Failure(() => Mapper<Holder>.Map(Json.From("""{"pt":5}""", Source))).Message);
        Assert.Contains("A JSON object is wanted", Failure(() => Mapper<Holder>.Map(Json.From("""{"maybePt":"x"}""", Source))).Message);
        Assert.Contains("A JSON object is wanted", Failure(() => Mapper<Holder>.Map(Json.From("""{"rec":[1]}""", Source))).Message);
        Assert.Equal(3, Mapper<Holder>.Map(Json.From("""{"pt":{"x":3},"maybePt":{"y":4},"rec":{"id":1}}""", Source))!.Pt.X);
    }

    [Fact]
    public void ARootThatIsNotAnObjectIsRefused()
    {
        Assert.Contains("A JSON object is wanted, and this is a JSON number.", Failure(() => Mapper<Rec>.Map(Json.From("5", Source))).Message);
        Assert.Contains("A JSON object is wanted, and this is a JSON array.", Failure(() => Mapper<Rec>.Map(Json.From("[1]", Source))).Message);
        Assert.Contains("A JSON object is wanted, and this is a JSON string.", Failure(() => Mapper<Rec>.Map(Json.From("\"x\"", Source))).Message);
        Assert.Contains("A JSON object is wanted", Failure(() => Source.Read<Rec>("true"u8)).Message);
        Assert.Contains("A JSON object is wanted", Failure(() => Mapper<Pt>.Map(Json.From(new MemoryStream("5"u8.ToArray()), Source))).Message);
    }

    [Fact]
    public void ElementsOfTheWrongKindAreRefusedByStreamToo()
    {
        Assert.Contains("A JSON object is wanted", Failure(() => Mapper<Rec>.MapAll(Json.From("[1,2,3]", Source))).Message);
        Assert.Contains("A JSON object is wanted", Failure(() => Source.ReadAll<Rec>("[{\"id\":1},\"x\"]"u8)).Message);

        List<Rec> good = [];
        DataException failure = Failure(() =>
        {
            foreach (Rec rec in Mapper<Rec>.Stream(Json.From(new MemoryStream("""[{"id":1},{"id":2},3]"""u8.ToArray()), Source)))
            {
                good.Add(rec);
            }
        });

        Assert.Equal([1, 2], good.Select(rec => rec.Id));
        Assert.Contains("A JSON object is wanted, and this is a JSON number.", failure.Message);
    }

    [Fact]
    public async Task ElementsOfTheWrongKindAreRefusedByStreamAsyncToo()
    {
        List<Rec> good = [];

        DataException failure = await Assert.ThrowsAsync<DataException>(async () =>
        {
            await foreach (Rec rec in Mapper<Rec>.StreamAsync(Json.From(new MemoryStream("""[{"id":1},[2]]"""u8.ToArray()), Source)))
            {
                good.Add(rec);
            }
        });

        Assert.Equal([1], good.Select(rec => rec.Id));
        Assert.Contains("A JSON object is wanted, and this is a JSON array.", failure.Message);
    }

    [Fact]
    public void AnItemThatIsNotAnObjectIsRefusedWhenMappedDirectlyToo()
    {
        using JsonDocument document = JsonDocument.Parse("[1,2]");

        Assert.Contains("A JSON object is wanted, and this is a JSON array.", Failure(() => Mapper<Rec>.Map(Source.Item(document.RootElement))).Message);
        Assert.Contains("A JSON object is wanted", Failure(() => Mapper<Rec>.MapAll(Source.Items(document.RootElement.EnumerateArray()))).Message);
    }

    [Fact]
    public void ANullElementOfAnArrayOfClassesIsNull()
    {
        List<Rec?> list = Mapper<List<Rec?>>.Map(Json.From("""[null,{"id":1}]""", Source))!;

        Assert.Null(list[0]);
        Assert.Equal(1, list[1]!.Id);

        Rec?[] array = Mapper<Rec?[]>.Map(Json.From("""[{"id":1},null]""", Source))!;

        Assert.Equal(1, array[0]!.Id);
        Assert.Null(array[1]);

        Lists lists = Mapper<Lists>.Map(Json.From("""{"recs":[null,{"id":3}],"recArray":[null],"rows":[null,[1]],"maps":[null,{"a":1}]}""", Source))!;

        Assert.Null(lists.Recs[0]);
        Assert.Equal(3, lists.Recs[1].Id);
        Assert.Null(lists.RecArray.Single());
        Assert.Null(lists.Rows[0]);
        Assert.Equal([1], lists.Rows[1]);
        Assert.Null(lists.Maps[0]);
        Assert.Equal(1, lists.Maps[1]["a"]);

        Cyc cyc = Mapper<Cyc>.Map(Json.From("""{"many":[null,{"id":"x","many":[null]}]}""", Source))!;

        Assert.Null(cyc.Many[0]);
        Assert.Null(cyc.Many[1].Many.Single());
    }

    [Fact]
    public void ANullElementIsNullWhereTheRootIsTheArrayToo()
    {
        Assert.Equal([null, 1], Mapper<Rec?>.MapAll(Json.From("""[null,{"id":1}]""", Source)).Select(rec => rec?.Id));
        Assert.Equal([null, 1], Source.ReadAll<Rec?>("""[null,{"id":1}]"""u8).Select(rec => rec?.Id));
        Assert.Equal([null, 1], Mapper<Rec?>.Stream(Json.From(new MemoryStream("""[null,{"id":1}]"""u8.ToArray()), Source)).Select(rec => rec?.Id));
        Assert.Equal([null, 5], Mapper<int?>.MapAll(Json.From("[null,5]", Source)));
        Assert.Equal([null, "a"], Mapper<string?>.MapAll(Json.From("""[null,"a"]""", Source)));
        Assert.Throws<DataException>(() => Mapper<int>.MapAll(Json.From("[1,null]", Source)));
        Assert.Throws<DataException>(() => Mapper<Pt>.MapAll(Json.From("[null]", Source)));
    }

    [Fact]
    public async Task ANullElementIsNullWhereTheRootIsTheArrayAsync()
    {
        List<Rec?> read = [];

        await foreach (Rec? rec in Mapper<Rec?>.StreamAsync(Json.From(new MemoryStream("""[null,{"id":1},null]"""u8.ToArray()), Source)))
        {
            read.Add(rec);
        }

        Assert.Equal([null, 1, null], read.Select(rec => rec?.Id));
    }

    [Fact]
    public async Task ANullElementOfAnArrayOfObjectsIsNull()
    {
        Assert.Null(Mapper<object>.MapAll(Json.From("[null,1]", Source))[0]);
        Assert.Null(Source.ReadAll<object>("[null]"u8)[0]);
        Assert.Null(Mapper<object>.Stream(Json.From(new MemoryStream("[null,1]"u8.ToArray()), Source)).First());
        Assert.Null(Mapper<List<object>>.Map(Json.From("[null,1]", Source))![0]);

        await foreach (object? item in Mapper<object>.StreamAsync(Json.From(new MemoryStream("[null]"u8.ToArray()), Source)))
        {
            Assert.Null(item);
        }

        Assert.Equal(JsonValueKind.Number, ((JsonElement)Mapper<object>.MapAll(Json.From("[1]", Source))[0]).ValueKind);
    }

    [Fact]
    public void AFailureInAnElementOfAListNamesThePropertyTheMemberAndTheElement()
    {
        DataException failure = Failure(() => Mapper<Lists>.Map(Json.From("""{"l":[1,"x"]}""", Source)));

        Assert.StartsWith("Property 'l' could not be read into Lists.L (List`1): The element at index 1 could not be read as Int32: ", failure.Message);
        Assert.Contains("'Number'", failure.Message);

        failure = Failure(() => Mapper<Lists>.Map(Json.From("""{"l":[1,null]}""", Source)));
        Assert.StartsWith("Property 'l' could not be read into Lists.L (List`1): The element at index 1 could not be read as Int32: ", failure.Message);

        failure = Failure(() => Mapper<Lists>.Map(Json.From("""{"a":[1,2,3.5]}""", Source)));
        Assert.StartsWith("Property 'a' could not be read into Lists.A (Int32[]): The element at index 2 could not be read as Int32: ", failure.Message);

        failure = Failure(() => Mapper<Lists>.Map(Json.From("""{"s":["a",5]}""", Source)));
        Assert.StartsWith("Property 's' could not be read into Lists.S (HashSet`1): The element at index 1 could not be read as String: ", failure.Message);

        failure = Failure(() => Mapper<Lists>.Map(Json.From("""{"rows":[[1],[2,"x"]]}""", Source)));
        Assert.StartsWith("Property 'rows' could not be read into Lists.Rows (List`1): The element at index 1 could not be read as List`1: The element at index 1 could not be read as Int32: ", failure.Message);
    }

    [Fact]
    public void AFailureInARootArrayAndInMapAllNamesTheElement()
    {
        DataException failure = Failure(() => Mapper<List<int>>.Map(Json.From("""[1,"x"]""", Source)));

        Assert.StartsWith("The JSON could not be read into List`1: The element at index 1 could not be read as Int32: ", failure.Message);

        failure = Failure(() => Mapper<int>.MapAll(Json.From("""[1,"x"]""", Source)));
        Assert.StartsWith("Element 1 of the JSON array could not be read into Int32: ", failure.Message);

        failure = Failure(() => Mapper<int>.Stream(Json.From(new MemoryStream("""[1,2,"x"]"""u8.ToArray()), Source)).ToList());
        Assert.StartsWith("Element 2 of the JSON array could not be read into Int32: ", failure.Message);

        failure = Failure(() => Mapper<int>.Map(Json.From("\"x\"", Source)));
        Assert.StartsWith("The JSON could not be read into Int32: ", failure.Message);
    }

    [Fact]
    public void AFailureInAnElementThatIsAnObjectNamesItsOwnPropertyOnce()
    {
        DataException failure = Failure(() => Mapper<Lists>.Map(Json.From("""{"recs":[{"id":1},{"id":"x"}]}""", Source)));

        Assert.StartsWith("Property 'id' could not be read into Rec.Id (Int32): ", failure.Message);
    }

    [Fact]
    public void AnEntryOfADictionaryThatCannotBeReadNamesTheEntry()
    {
        Dictionary<string, int> good = Mapper<Dictionary<string, int>>.Map(Json.From("""{"a":1}""", Source))!;

        Assert.Equal(1, good["a"]);

        DataException failure = Failure(() => Mapper<Dictionary<string, int>>.Map(Json.From("""{"a":1,"b":"x"}""", Source)));

        Assert.StartsWith("The JSON could not be read into Dictionary`2: The entry 'b' could not be read as Int32: ", failure.Message);
    }

    [Fact]
    public void AnElementsMemberOfTheViewTypesOutlivesTheDocument()
    {
        Views views = Mapper<Views>.Map(Json.From("""{"e":[1,{"a":2}],"h":[1,2],"ho":[1,"two",null],"maybes":[1,null,{}],"one":[3],"read":[4,5],"set":[6]}""", Source))!;

        Assert.Equal(["1", """{"a":2}"""], views.E!.Select(element => element.GetRawText()));
        Assert.Equal(["1", "2"], views.H!.Select(element => element.GetRawText()).OrderBy(text => text));
        Assert.Equal(3, views.HO!.Count);
        Assert.Contains(views.HO, item => item is JsonElement { ValueKind: JsonValueKind.String } text && text.GetString() == "two");
        Assert.Contains(null, views.HO);
        Assert.Equal(1, views.Maybes![0]!.Value.GetInt32());
        Assert.Null(views.Maybes[1]);
        Assert.Equal("{}", views.Maybes[2]!.Value.GetRawText());
        Assert.Equal("[3]", views.One!.Value.GetRawText());
        Assert.Equal(5, views.Read![1].GetInt32());
        Assert.Equal(6, views.Set!.Single().GetInt32());

        // Enumerated twice, and after the garbage a parse leaves behind: the elements are copies, not views.
        GC.Collect();
        Assert.Equal(2, views.E!.Count());
        Assert.Equal(2, views.E!.Count());
    }

    [Fact]
    public void ARootThatIsAViewOfElementsOutlivesTheDocument()
    {
        IEnumerable<JsonElement> elements = Mapper<IEnumerable<JsonElement>>.Map(Json.From("""[{"a":1}]""", Source))!;

        Assert.Equal(["""{"a":1}"""], elements.Select(element => element.GetRawText()));

        JsonElement? nullable = Mapper<JsonElement?>.Map(Json.From("""{"a":[1]}""", Source));

        Assert.Equal("""{"a":[1]}""", nullable!.Value.ToString());

        List<JsonElement?> list = Mapper<List<JsonElement?>>.Map(Json.From("""[1,null,{}]""", Source))!;

        Assert.Equal("1", list[0]!.Value.ToString());
        Assert.Null(list[1]);
        Assert.Equal("{}", list[2]!.Value.ToString());
        Assert.Equal("[1]", Mapper<JsonElement?>.MapAll(Json.From("[[1]]", Source))[0]!.Value.ToString());
        Assert.Null(Mapper<JsonElement?>.Map(Json.From("null", Source)));
    }

    [Fact]
    public void ATypeWithoutAConversionOfItsOwnIsReadAsTheRootAnElementAndAValue()
    {
        Assert.Equal(new Uri("http://a/b"), Mapper<Uri>.Map(Json.From("\"http://a/b\"")));
        Assert.Equal(new Version(1, 2, 3), Mapper<Version>.Map(Json.From("\"1.2.3\"")));
        Assert.Equal(new BigInteger(5), Mapper<BigInteger>.Map(Json.From("5")));
        Assert.Equal(BigInteger.Parse("123456789012345678901234567890"), Mapper<BigInteger>.Map(Json.From("123456789012345678901234567890")));
        Assert.Equal([new Version(1, 2)], Mapper<List<Version>>.Map(Json.From("""["1.2"]""")));
        Assert.Equal([new Uri("http://a/")], Mapper<Uri>.MapAll(Json.From("""["http://a/"]""")));
        Assert.Equal([new Version(1, 0), new Version(2, 1)], Mapper<Version>.Stream(Json.From(new MemoryStream("""["1.0","2.1"]"""u8.ToArray()))));
        Assert.Equal(new Version(1, 2), Mapper<Dictionary<string, Version>>.Map(Json.From("""{"v":"1.2"}"""))!["v"]);
        Assert.Equal(new Uri("http://a/b"), Mapper<Dictionary<string, Uri>>.Map(Json.From("""{"u":"http://a/b"}"""))!["u"]);
        Assert.Equal([new BigInteger(1), new BigInteger(2)], Mapper<BigInteger[]>.Map(Json.From("[1,2]"))!);
        Assert.Null(Mapper<Version?>.Map(Json.From("null")));
        Assert.Throws<DataException>(() => Mapper<Version>.Map(Json.From("\"x\"")));
        Assert.Throws<DataException>(() => Mapper<Version>.Map(Json.From("5")));
        Assert.Throws<DataException>(() => Mapper<BigInteger>.Map(Json.From("\"5\"")));
        Assert.Throws<DataException>(() => Mapper<BigInteger>.Map(Json.From("1.5")));
    }

    [Fact]
    public void ATypeWithoutAConversionOfItsOwnIsReadAsAMemberOfEveryShape()
    {
        Rare rare = Mapper<Rare>.Map(Json.From("""{"address":"http://a/b","release":"1.2","big":12345678901234567890123,"addresses":["http://x/","http://y/"],"releases":{"a":"1.0","b":"2.0"},"bigs":[1,22222222222222222222222]}"""))!;

        Assert.Equal(new Uri("http://a/b"), rare.Address);
        Assert.Equal(new Version(1, 2), rare.Release);
        Assert.Equal(BigInteger.Parse("12345678901234567890123"), rare.Big);
        Assert.Equal([new Uri("http://x/"), new Uri("http://y/")], rare.Addresses);
        Assert.Equal(new Version(2, 0), rare.Releases!["b"]);
        Assert.Equal([BigInteger.One, BigInteger.Parse("22222222222222222222222")], rare.Bigs!);
    }

#if NET
    [Fact]
    public void TheHalfAndTheWideIntegersAreReadAsTheRootAnElementAndAValue()
    {
        Assert.Equal((Half)1.5, Mapper<Half>.Map(Json.From("1.5")));
        Assert.Equal((Int128)5, Mapper<Int128>.Map(Json.From("5")));
        Assert.Equal((UInt128)7, Mapper<UInt128>.Map(Json.From("7")));
        Assert.Equal([(Half)1.5, (Half)2], Mapper<Half[]>.Map(Json.From("[1.5,2]"))!);
        Assert.Equal((Half)0.5, Mapper<Dictionary<string, Half>>.Map(Json.From("""{"h":0.5}"""))!["h"]);
        Assert.Equal([(Int128)1], Mapper<Int128>.MapAll(Json.From("[1]")));
        Assert.Equal([(Half)1.5, (Half)2], Mapper<Rare2>.Map(Json.From("""{"halves":[1.5,2]}"""))!.Halves!);
    }

    public sealed class Rare2
    {
        public Half[]? Halves { get; set; }

        public Half One { get; set; }
    }

    [Fact]
    public void AHalfThatIsOutOfRangeIsAFailure()
    {
        DataException failure = Failure(() => Mapper<Rare2>.Map(Json.From("""{"one":1e10}""")));

        Assert.StartsWith("Property 'one' could not be read into Rare2.One (Half): ", failure.Message);
        Assert.Contains("out of the range", failure.Message);
        Assert.Throws<DataException>(() => Mapper<Half>.Map(Json.From("-1e10")));
        Assert.Throws<DataException>(() => Mapper<Half[]>.Map(Json.From("[1e10]")));
        Assert.Equal((Half)65504, Mapper<Half>.Map(Json.From("65504")));
        Assert.Equal((Half)0, Mapper<Half>.Map(Json.From("1e-10")));
    }

    [Theory]
    [InlineData("12:34")]
    [InlineData("1:2:3")]
    [InlineData("12:34:56")]
    [InlineData("12:34:56.1")]
    [InlineData("12:34:56.1234567")]
    [InlineData("12:34:56.12345678")]
    [InlineData("24:00:00")]
    [InlineData("12")]
    [InlineData("1:2")]
    [InlineData("12:3")]
    [InlineData(" 12:34:56")]
    [InlineData("12:34:56 ")]
    [InlineData("12:34:56Z")]
    [InlineData("T12:34:56")]
    [InlineData("12:34:56.")]
    [InlineData("-1:00:00")]
    [InlineData("12:34:5")]
    [InlineData("00:00:00.0000000")]
    [InlineData("12:34:56.0")]
    [InlineData("12:34:60")]
    [InlineData("09:5")]
    [InlineData("")]
    [InlineData("12:34:56.1234567.1")]
    public void ATimeOfDayIsReadAsTheSerializerReadsIt(string text)
    {
        string json = JsonSerializer.Serialize(text);
        TimeOnly? expected = null;

        try
        {
            expected = JsonSerializer.Deserialize<TimeOnly>(json);
        }
        catch (JsonException)
        {
        }

        if (expected is { } time)
        {
            Assert.Equal(time, Mapper<TimeOnly>.Map(Json.From(json)));
        }
        else
        {
            Assert.Throws<DataException>(() => Mapper<TimeOnly>.Map(Json.From(json)));
        }
    }
#endif

    [Theory]
    [InlineData(" 00:00:05 ")]
    [InlineData(" 5")]
    [InlineData("5 ")]
    [InlineData("5")]
    [InlineData("00:00:05")]
    [InlineData("1.00:00:05")]
    [InlineData("-00:00:05")]
    [InlineData("00:00:05.5")]
    [InlineData("1:2:3")]
    [InlineData("00:05")]
    [InlineData("12:34")]
    [InlineData("5.00:00")]
    [InlineData("00:00:05 ")]
    [InlineData("\t00:00:05")]
    [InlineData("00:00:05\n")]
    public void ADurationIsReadAsTheSerializerReadsIt(string text)
    {
        string json = JsonSerializer.Serialize(text);
        TimeSpan? expected = null;

        try
        {
            expected = JsonSerializer.Deserialize<TimeSpan>(json);
        }
        catch (JsonException)
        {
        }

        if (expected is { } span)
        {
            Assert.Equal(span, Mapper<TimeSpan>.Map(Json.From(json)));
        }
        else
        {
            Assert.Throws<DataException>(() => Mapper<TimeSpan>.Map(Json.From(json)));
        }
    }

    [Fact]
    public void AFailureNamesThePropertyAsTheNamingPolicySpellsIt()
    {
        // The name is made when the value is described, before any document is seen, so it is the policy's form of the member's name.
        Assert.StartsWith("Property 'v' could not be read into Box`1.V (Int32): ", Failure(() => Mapper<Box<int>>.Map(Json.From("""{"V":"x"}""", Source))).Message);
        Assert.StartsWith("Property 'v' could not be read into Box`1.V (Int32): ", Failure(() => Mapper<Box<int>>.Map(Json.From("""{"v":"x"}""", Source))).Message);
        Assert.StartsWith("Property 'V' could not be read into Box`1.V (Int32): ", Failure(() => Mapper<Box<int>>.Map(Json.From("""{"V":"x"}""", new JsonSource(null)))).Message);
    }

    [Fact]
    public void AMissingConstructorArgumentGetsTheDefaultItDeclaresAsForEverySource()
    {
        Constructed constructed = Mapper<Constructed>.Map(Json.From("""{"a":1}""", Source))!;

        Assert.Equal(1, constructed.A);
        Assert.Equal("dflt", constructed.B);
        Assert.Equal(7, constructed.C);

        // The engine's rule for every source (docs/sources.md): a missing argument gets the default its parameter declares.
        Constructed fromRow = Mapper<Constructed>.Map(new Dictionary<string, object?> { ["a"] = 1 })!;

        Assert.Equal("dflt", fromRow.B);
        Assert.Equal(7, fromRow.C);
    }

    [Fact]
    public void AnElementThatIsBiggerThanTheBlocksIsReadOnceItIsWhole()
    {
        string big = new('x', 3_000_000);
        byte[] json = Encoding.UTF8.GetBytes($$"""[{"id":1,"name":"{{big}}"},{"id":2,"name":"b"}]""");

        foreach (int block in new[] { 1000, 8192 })
        {
            List<Rec> recs = [.. Mapper<Rec>.Stream(Json.From(new BlockStream(json, block), Source))];

            Assert.Equal(2, recs.Count);
            Assert.Equal(big, recs[0].Name);
            Assert.Equal("b", recs[1].Name);
        }
    }

    [Fact]
    public void AnElementWithBracketsAndEscapesInItsStringsIsFoundWhole()
    {
        string json = """[{"id":1,"name":"} ] \" \\ { ["},{"id":2,"name":"\\"},[1,[2,"]"]],"\"",{"id":3,"name":"\\\"}"}]""";
        byte[] bytes = Encoding.UTF8.GetBytes(json);

        foreach (int block in new[] { 1, 2, 3, 5, 7, 11 })
        {
            List<JsonElement> elements = [.. Mapper<JsonElement>.Stream(Json.From(new BlockStream(bytes, block), Source))];

            Assert.Equal(5, elements.Count);
            Assert.Equal("} ] \" \\ { [", elements[0].GetProperty("name").GetString());
            Assert.Equal("\\", elements[1].GetProperty("name").GetString());
            Assert.Equal("[1,[2,\"]\"]]", elements[2].GetRawText());
            Assert.Equal("\"", elements[3].GetString());
            Assert.Equal("\\\"}", elements[4].GetProperty("name").GetString());
        }
    }

    private sealed class BlockStream(byte[] data, int size) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => data.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int taken = Math.Min(Math.Min(size, count), data.Length - _position);
            Array.Copy(data, _position, buffer, offset, taken);
            _position += taken;
            return taken;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
