using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;

/// <summary>
/// Reads of JSON that went wrong at the edges: properties that only a constructor
/// sets, sequences of elements held in other collections, items refused at the root
/// of a mapper, an entry of a dictionary that is no object, and a root that is JSON null.
/// </summary>
public sealed class JsonElementReadTests
{
    public sealed class Named
    {
        public Named(string first, int count)
        {
            First = first;
            Count = count;
        }

        [JsonPropertyName("first_name")]
        public string First { get; }

        public int Count { get; }
    }

    public sealed class Ignoring
    {
        public Ignoring(string first, string? skip = "declared")
        {
            First = first;
            Skip = skip;
        }

        public string First { get; }

        [JsonIgnore]
        public string? Skip { get; }
    }

    public sealed class Aliased
    {
        public Aliased(string a)
        {
            A = a;
        }

        [JsonPropertyName("zz")]
        [SourceName("alt")]
        public string A { get; }
    }

    public sealed class Elements
    {
        public IEnumerable<JsonElement>? Sequence { get; set; }
    }

    public sealed class Nested
    {
        public List<IEnumerable<JsonElement>>? InList { get; set; }

        public IEnumerable<JsonElement>[]? InArray { get; set; }

        public IEnumerable<IEnumerable<JsonElement>>? InSequence { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }
    }

    public sealed class Line
    {
        public string? Product { get; set; }
    }

    public sealed class Lines
    {
        public Dictionary<string, Line?>? ByName { get; set; }
    }

    // ---- a get-only property that a constructor parameter stands for

    [Fact]
    public void AGetOnlyPropertyIsReadUnderItsJsonPropertyName()
    {
        Assert.Equal("a", Json.Read<Named>("""{"first_name":"a","count":1}""")!.First);
        Assert.Equal("a", Json.Read<Named>("""{"first_name":"a","first":"b","count":1}""")!.First);
    }

    [Fact]
    public void AGetOnlyPropertyThatJsonIgnoreLeavesOutIsNotReadThroughItsParameter()
    {
        Ignoring result = Json.Read<Ignoring>("""{"first":"a","skip":"s"}""")!;

        Assert.Equal("a", result.First);
        Assert.Equal("declared", result.Skip);
    }

    [Fact]
    public void ThePropertyNameIsTriedBeforeTheSourceNameAndTheOwnNameNotAtAll()
    {
        Assert.Equal("x", Json.Read<Aliased>("""{"zz":"x"}""")!.A);
        Assert.Equal("y", Json.Read<Aliased>("""{"alt":"y"}""")!.A);
        Assert.Null(Json.Read<Aliased>("""{"a":"z"}""")!.A);
    }

    // ---- a sequence of elements, shared between threads

    [Fact]
    public void TheElementsOfAnArrayCanBeEnumeratedByManyThreadsAtOnce()
    {
        const string json = """{"sequence":[1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20]}""";
        int failures = 0;

        for (int round = 0; round < 1500; round++)
        {
            IEnumerable<JsonElement> sequence = Json.Read<Elements>(json)!.Sequence!;
            using Barrier barrier = new(4);
            int[] sums = new int[4];
            Thread[] threads = new Thread[4];

            for (int i = 0; i < threads.Length; i++)
            {
                int slot = i;
                threads[i] = new Thread(() =>
                {
                    try
                    {
                        barrier.SignalAndWait();
                        sums[slot] = sequence.Sum(element => element.GetInt32());
                    }
                    catch (Exception)
                    {
                        sums[slot] = -1;
                    }
                });
                threads[i].Start();
            }

            foreach (Thread thread in threads)
            {
                thread.Join();
            }

            if (sums.Any(sum => sum != 210))
            {
                failures++;
            }
        }

        Assert.Equal(0, failures);
    }

    // ---- sequences of elements inside other collections

    [Fact]
    public void ASequenceOfElementsInAListAnArrayOrASequenceStaysUsableAfterTheRead()
    {
        Nested result = Json.Read<Nested>("""{"inList":[[1,2],[3]],"inArray":[[4],[5,6]],"inSequence":[[9],[10]]}""")!;

        Assert.Equal([3, 3], result.InList!.Select(sequence => sequence.Sum(element => element.GetInt32())));
        Assert.Equal([4, 11], result.InArray!.Select(sequence => sequence.Sum(element => element.GetInt32())));
        Assert.Equal([9, 10], result.InSequence!.Select(sequence => sequence.Sum(element => element.GetInt32())));
    }

    [Fact]
    public void ASequenceOfElementsInAListAtTheRootStaysUsableForBytesAndText()
    {
        List<IEnumerable<JsonElement>> fromBytes = Json.Read<List<IEnumerable<JsonElement>>>("[[1,2],[3]]"u8)!;
        List<IEnumerable<JsonElement>> fromText = Json.Read<List<IEnumerable<JsonElement>>>("[[1,2],[3]]")!;

        Assert.Equal([3, 3], fromBytes.Select(sequence => sequence.Sum(element => element.GetInt32())));
        Assert.Equal([3, 3], fromText.Select(sequence => sequence.Sum(element => element.GetInt32())));
    }

    // ---- an item that is no object, handed to a mapper

    [Fact]
    public void AnElementThatIsNoObjectIsRefusedByMapperAsTheTypeThatCouldNotBeRead()
    {
        using JsonDocument number = JsonDocument.Parse("5");

        DataException error = Assert.Throws<DataException>(() => Mapper<Order>.Map(number.RootElement));

        Assert.Equal("Order could not be read: A JSON object is wanted, and this is a JSON number.", error.Message);
    }

    [Fact]
    public void ManyElementsOfWhichOneIsNoObjectAreRefusedTheSameWay()
    {
        using JsonDocument document = JsonDocument.Parse("[{},5]");

        DataException error = Assert.Throws<DataException>(() => Mapper<Order>.MapAll(document.RootElement.EnumerateArray().ToList()));

        Assert.Equal("Order could not be read: A JSON object is wanted, and this is a JSON number.", error.Message);
    }

    // ---- an entry of a dictionary that is no object

    [Fact]
    public void AnEntryThatIsNoObjectNamesTheMemberAndTheEntry()
    {
        DataException error = Assert.Throws<DataException>(() => Json.Read<Lines>("""{"byName":{"a":5}}"""));

        Assert.Equal(
            "Property 'byName' could not be read into Lines.ByName (Dictionary`2): The entry 'a' could not be read as Line: A JSON object is wanted, and this is a JSON number.",
            error.Message);
    }

    [Fact]
    public void AnEntryThatIsNoObjectAtTheRootNamesTheEntry()
    {
        DataException error = Assert.Throws<DataException>(() => Json.Read<Dictionary<string, Line>>("""{"b":5}"""));

        Assert.StartsWith("The JSON could not be read into Dictionary`2: The entry 'b' could not be read as Line: ", error.Message, StringComparison.Ordinal);
    }

    // ---- a root that is JSON null

    [Fact]
    public void AJsonElementThatIsNotTheRootIsTheElementOfKindNull()
    {
        Assert.Equal(JsonValueKind.Undefined, Json.Read<JsonElement>("null").ValueKind);
        Assert.Equal(JsonValueKind.Null, Json.ReadAll<JsonElement>("[null]")[0].ValueKind);
        Assert.Equal(JsonValueKind.Null, Json.Read<List<JsonElement>>("[null]")![0].ValueKind);
        Assert.Equal(JsonValueKind.Null, Json.Read<Dictionary<string, JsonElement>>("""{"a":null}""")!["a"].ValueKind);
    }

    [Fact]
    public void AnythingElseReadFromNullIsNull()
    {
        Assert.Null(Json.Read<Order>("null"));
        Assert.Null(Json.Read<JsonElement?>("null"));
    }

#if NET
    // ---- a zero written with a sign

    [Fact]
    public void AnUnsignedWideIntegerIsReadFromANegativeZero()
    {
        Assert.Equal(UInt128.Zero, Json.Read<UInt128>("-0"));
        Assert.Equal(Int128.Zero, Json.Read<Int128>("-0"));
        Assert.Throws<DataException>(() => Json.Read<UInt128>("-1"));
    }
#endif
}
