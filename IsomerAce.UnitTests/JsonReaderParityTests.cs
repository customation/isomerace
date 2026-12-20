using System.Data;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// Reading JSON from the reader gives what reading the parsed document gives, for every text that a type can be given:
/// documents made from fixed seeds, each read both ways, with the values and the failures compared, the class and the full
/// message of a failure included.
/// </summary>
public sealed class JsonReaderParityTests
{
    private const int Documents = 500;

    public enum Color
    {
        Red,
        Green = 5,
        Blue,
    }

    [Flags]
    public enum Permission
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    public sealed class Leaf
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public double Score { get; set; }

        public bool Flag { get; set; }
    }

    public sealed class Wide
    {
        public int Field00 { get; set; }

        public string? Field01 { get; set; }

        public long Field02 { get; set; }

        public double Field03 { get; set; }

        public bool Field04 { get; set; }

        public decimal Field05 { get; set; }

        public int Field06 { get; set; }

        public string? Field07 { get; set; }

        public long Field08 { get; set; }

        public double Field09 { get; set; }

        public bool Field10 { get; set; }

        public decimal Field11 { get; set; }

        public int Field12 { get; set; }

        public string? Field13 { get; set; }

        public long Field14 { get; set; }

        public double Field15 { get; set; }

        public bool Field16 { get; set; }

        public decimal Field17 { get; set; }

        public int Field18 { get; set; }

        public string? Field19 { get; set; }
    }

    public sealed class Tree
    {
        public string? Label { get; set; }

        public Tree? Next { get; set; }

        public List<Tree>? Kids { get; set; }

        public Dictionary<string, int>? Counts { get; set; }

        public int[]? Marks { get; set; }

        public HashSet<string>? Tags { get; set; }

        public Leaf? Leaf { get; set; }

        public List<List<int>>? Rows { get; set; }

        public Dictionary<string, Leaf>? Leaves { get; set; }
    }

    public sealed class Scalars
    {
        public bool Bool { get; set; }

        public byte Byte { get; set; }

        public sbyte SByte { get; set; }

        public short Short { get; set; }

        public ushort UShort { get; set; }

        public int Int { get; set; }

        public uint UInt { get; set; }

        public long Long { get; set; }

        public ulong ULong { get; set; }

        public float Float { get; set; }

        public double Double { get; set; }

        public decimal Decimal { get; set; }

        public string? String { get; set; }

        public char Char { get; set; }

        public Guid Guid { get; set; }

        public DateTime DateTime { get; set; }

        public DateTimeOffset DateTimeOffset { get; set; }

        public TimeSpan TimeSpan { get; set; }

        public byte[]? Bytes { get; set; }

        public Uri? Uri { get; set; }

        public Version? Version { get; set; }

        public Color Color { get; set; }

        public Permission Permission { get; set; }

        public JsonElement Element { get; set; }

        public object? Anything { get; set; }

        public int? MaybeInt { get; set; }

        public Color? MaybeColor { get; set; }

        public DateTime? MaybeDate { get; set; }

        public BigInteger Big { get; set; }

        public IntPtr Pointer { get; set; }

#if NET
        public DateOnly Date { get; set; }

        public TimeOnly Time { get; set; }

        public Half Half { get; set; }

        public Int128 Wide { get; set; }

        public UInt128 UnsignedWide { get; set; }
#endif
    }

    public sealed record Dot(int X, int Y = 7, string? Label = null);

    public sealed class Marked
    {
        [JsonPropertyName("exact_name")]
        public int Renamed { get; set; }

        [SourceName("alt")]
        public string? Aliased { get; set; }

        [JsonIgnore]
        public int Hidden { get; set; }

#if NET10_0_OR_GREATER
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
#endif
        public int OnlyRead { get; set; }

        public int Plain { get; set; }

        [SourceName("PlainAlso")]
        [SourceName("plainAlso2")]
        public long Many { get; set; }
    }

    public sealed class Initialised
    {
        public int A { get; init; }

        public string? B { get; init; }

        public List<int> C { get; init; } = [];
    }

    public struct Pair
    {
        public int X { get; set; }

        public string? Y { get; set; }
    }

    public sealed class Fields
    {
        public int Number;

        public string? Text;

        public List<Leaf>? Leaves;
    }

    private static void Same<T>(Type type, int seed, int count = Documents, int depth = 3)
    {
        JsonGenerator generator = new(seed);

        for (int i = 0; i < count; i++)
        {
            string text = generator.Object(type, depth);
            byte[] utf8 = JsonBytes.Of(text);

            Assert.True(
                JsonParity.Parsed<T>(utf8) == JsonParity.Reader<T>(utf8),
                $"{typeof(T).Name}, document {i}: {text}\nreader:  {JsonParity.Reader<T>(utf8)}\nparsed:  {JsonParity.Parsed<T>(utf8)}");

            string list = "[" + text + "," + generator.Object(type, depth, 0) + "]";
            byte[] listBytes = JsonBytes.Of(list);

            Assert.True(
                JsonParity.ParsedAll<T>(listBytes) == JsonParity.ReaderAll<T>(listBytes),
                $"{typeof(T).Name}, list {i}: {list}\nreader:  {JsonParity.ReaderAll<T>(listBytes)}\nparsed:  {JsonParity.ParsedAll<T>(listBytes)}");

            // Documents with several values that cannot be read, which of them is reported is the document's.
            string failing = generator.Object(type, depth, 4);
            byte[] failingBytes = JsonBytes.Of(failing);

            Assert.True(
                JsonParity.Parsed<T>(failingBytes) == JsonParity.Reader<T>(failingBytes),
                $"{typeof(T).Name}, failing document {i}: {failing}\nreader:  {JsonParity.Reader<T>(failingBytes)}\nparsed:  {JsonParity.Parsed<T>(failingBytes)}");

            string failingList = "[" + generator.Object(type, depth, 0) + "," + failing + "," + generator.Object(type, depth, 3) + "]";
            byte[] failingListBytes = JsonBytes.Of(failingList);

            Assert.True(
                JsonParity.ParsedAll<T>(failingListBytes) == JsonParity.ReaderAll<T>(failingListBytes),
                $"{typeof(T).Name}, failing list {i}: {failingList}\nreader:  {JsonParity.ReaderAll<T>(failingListBytes)}\nparsed:  {JsonParity.ParsedAll<T>(failingListBytes)}");
        }
    }

    [Theory]
    [InlineData(typeof(Leaf))]
    [InlineData(typeof(Wide))]
    [InlineData(typeof(Tree))]
    [InlineData(typeof(Scalars))]
    [InlineData(typeof(Dot))]
    [InlineData(typeof(Marked))]
    [InlineData(typeof(Initialised))]
    [InlineData(typeof(Pair))]
    [InlineData(typeof(Fields))]
    [InlineData(typeof(List<Leaf>))]
    [InlineData(typeof(Dictionary<string, Tree>))]
    [InlineData(typeof(int?))]
    [InlineData(typeof(JsonElement))]
    public void TheseTypesAreBuiltFromTheReader(Type type)
    {
        Assert.True(JsonParity.ReadsFromTheReader(type));
    }

    [Fact]
    public void ASmallObjectIsReadAsItIsFromTheDocument() => Same<Leaf>(typeof(Leaf), 1);

    [Fact]
    public void AnObjectOfTwentyMembersIsReadAsItIsFromTheDocument() => Same<Wide>(typeof(Wide), 2);

    [Fact]
    public void ObjectsThatContainObjectsListsAndDictionariesAreReadAsTheyAreFromTheDocument() => Same<Tree>(typeof(Tree), 3, depth: 4);

    [Fact]
    public void EveryKindOfScalarIsReadAsItIsFromTheDocument() => Same<Scalars>(typeof(Scalars), 4, 800);

    [Fact]
    public void ARecordWithDefaultsIsReadAsItIsFromTheDocument() => Same<Dot>(typeof(Dot), 5);

    [Fact]
    public void NamesFromAttributesAndAliasesAreReadAsTheyAreFromTheDocument() => Same<Marked>(typeof(Marked), 6);

    [Fact]
    public void MembersThatCanOnlyBeSetOnConstructionAreReadAsTheyAreFromTheDocument() => Same<Initialised>(typeof(Initialised), 7);

    [Fact]
    public void AStructIsReadAsItIsFromTheDocument() => Same<Pair>(typeof(Pair), 8);

    [Fact]
    public void FieldsAreReadAsTheyAreFromTheDocument() => Same<Fields>(typeof(Fields), 9);

    [Fact]
    public void ObjectsThatAreNotWhatTheTypeWantsAreRefusedAsTheyAreFromTheDocument()
    {
        string[] texts =
        [
            "5", "\"x\"", "[]", "[{}]", "true", "{}", "{\"id\":1}", "[1,2]", "null", "[null]", "[null,{\"id\":2}]", "[5]", "[[]]",
            "{\"id\":{\"id\":1}}", "{\"name\":[1]}", "{\"name\":{}}", "{\"score\":\"1\"}", "{\"flag\":1}", "{\"flag\":\"true\"}",
        ];

        foreach (string text in texts)
        {
            byte[] utf8 = JsonBytes.Of(text);

            Assert.Equal(JsonParity.Parsed<Leaf>(utf8), JsonParity.Reader<Leaf>(utf8));
            Assert.Equal(JsonParity.ParsedAll<Leaf>(utf8), JsonParity.ReaderAll<Leaf>(utf8));
            Assert.Equal(JsonParity.Parsed<List<Leaf>>(utf8), JsonParity.Reader<List<Leaf>>(utf8));
        }
    }

    [Fact]
    public void ARootThatIsNotAnObjectIsReadAsItIsFromTheDocument()
    {
        string[] texts =
        [
            "1", "-5", "1.5", "\"x\"", "\"\"", "true", "null", "[1,2,3]", "[1,\"a\"]", "[]", "[null]", "{\"a\":1,\"b\":2}", "{\"a\":\"x\"}", "{}",
            "3000000000", "\"5\"", "[[1],[2,\"x\"]]", "{\"a\":[1],\"b\":2}", "\"2024-03-05\"", "\"Red\"", "[\"Red\",5,\"nope\"]",
        ];

        foreach (string text in texts)
        {
            byte[] utf8 = JsonBytes.Of(text);

            Assert.Equal(JsonParity.Parsed<int>(utf8), JsonParity.Reader<int>(utf8));
            Assert.Equal(JsonParity.Parsed<int?>(utf8), JsonParity.Reader<int?>(utf8));
            Assert.Equal(JsonParity.Parsed<string>(utf8), JsonParity.Reader<string>(utf8));
            Assert.Equal(JsonParity.Parsed<bool>(utf8), JsonParity.Reader<bool>(utf8));
            Assert.Equal(JsonParity.Parsed<Color>(utf8), JsonParity.Reader<Color>(utf8));
            Assert.Equal(JsonParity.Parsed<DateTime>(utf8), JsonParity.Reader<DateTime>(utf8));
            Assert.Equal(JsonParity.Parsed<int[]>(utf8), JsonParity.Reader<int[]>(utf8));
            Assert.Equal(JsonParity.Parsed<List<int>>(utf8), JsonParity.Reader<List<int>>(utf8));
            Assert.Equal(JsonParity.Parsed<List<int?>>(utf8), JsonParity.Reader<List<int?>>(utf8));
            Assert.Equal(JsonParity.Parsed<List<string>>(utf8), JsonParity.Reader<List<string>>(utf8));
            Assert.Equal(JsonParity.Parsed<List<List<int>>>(utf8), JsonParity.Reader<List<List<int>>>(utf8));
            Assert.Equal(JsonParity.Parsed<HashSet<Color>>(utf8), JsonParity.Reader<HashSet<Color>>(utf8));
            Assert.Equal(JsonParity.Parsed<Dictionary<string, int>>(utf8), JsonParity.Reader<Dictionary<string, int>>(utf8));
            Assert.Equal(JsonParity.Parsed<IReadOnlyDictionary<string, string>>(utf8), JsonParity.Reader<IReadOnlyDictionary<string, string>>(utf8));
            Assert.Equal(JsonParity.Parsed<IEnumerable<int>>(utf8), JsonParity.Reader<IEnumerable<int>>(utf8));
            Assert.Equal(JsonParity.Parsed<JsonElement>(utf8), JsonParity.Reader<JsonElement>(utf8));
            Assert.Equal(JsonParity.Parsed<object>(utf8), JsonParity.Reader<object>(utf8));
            Assert.Equal(JsonParity.Parsed<List<JsonElement>>(utf8), JsonParity.Reader<List<JsonElement>>(utf8));

            Assert.Equal(JsonParity.ParsedAll<int>(utf8), JsonParity.ReaderAll<int>(utf8));
            Assert.Equal(JsonParity.ParsedAll<int?>(utf8), JsonParity.ReaderAll<int?>(utf8));
            Assert.Equal(JsonParity.ParsedAll<string>(utf8), JsonParity.ReaderAll<string>(utf8));
            Assert.Equal(JsonParity.ParsedAll<List<int>>(utf8), JsonParity.ReaderAll<List<int>>(utf8));
            Assert.Equal(JsonParity.ParsedAll<Dictionary<string, int>>(utf8), JsonParity.ReaderAll<Dictionary<string, int>>(utf8));
            Assert.Equal(JsonParity.ParsedAll<Leaf>(utf8), JsonParity.ReaderAll<Leaf>(utf8));
            Assert.Equal(JsonParity.ParsedAll<object>(utf8), JsonParity.ReaderAll<object>(utf8));
        }
    }

    [Fact]
    public void ADocumentThatIsDeepIsReadAsItIsFromTheDocument()
    {
        foreach (int depth in new[] { 5, 30, 60, 62, 63, 64, 65, 100 })
        {
            string text = string.Concat(Enumerable.Repeat("{\"next\":", depth)) + "{\"label\":\"x\"}" + new string('}', depth);
            byte[] utf8 = JsonBytes.Of(text);

            Assert.Equal(JsonParity.Parsed<Tree>(utf8), JsonParity.Reader<Tree>(utf8));
        }
    }

    [Fact]
    public void TextThatIsNotJsonIsAJsonExceptionFromTheReaderAsFromTheDocument()
    {
        string[] texts =
        [
            "", " ", "{", "}", "[", "{\"id\":", "{\"id\":1", "{\"id\":1,}", "{\"id\":01}", "{id:1}", "{'id':1}", "{\"id\":1} x", "{} {}", "[1,]", "[1 2]",
            "{\"id\":tru}", "{\"id\":\"abc}", "\"abc", "nul", "{\"a\":1,\"a\"}", "/* c */ {}", "{\"id\":1 // c\n}", "{\"id\":NaN}", "{\"id\":-}", "\u0001",
        ];

        foreach (string text in texts)
        {
            byte[] utf8 = JsonBytes.Of(text);

            Assert.Equal(JsonParity.Parsed<Leaf>(utf8), JsonParity.Reader<Leaf>(utf8));
            Assert.Equal(JsonParity.Parsed<int>(utf8), JsonParity.Reader<int>(utf8));
            Assert.Equal(JsonParity.Parsed<List<int>>(utf8), JsonParity.Reader<List<int>>(utf8));
            Assert.Equal(JsonParity.ParsedAll<Leaf>(utf8), JsonParity.ReaderAll<Leaf>(utf8));
            Assert.NotNull(JsonParity.Reader<Leaf>(utf8).Error);
        }
    }

    [Fact]
    public void TextThatIsNotJsonInsideAListOrADictionaryIsAJsonExceptionFromTextBytesAndStream()
    {
        string deep = "[[" + new string('[', 63) + new string(']', 63) + "]]";

        (Type Type, string Text)[] cases =
        [
            (typeof(List<int>), "[1,2,]"),
            (typeof(List<int>), "[1 2]"),
            (typeof(List<int>), "[1,,2]"),
            (typeof(List<int>), "[1,2}"),
            (typeof(Dictionary<string, int>), "{\"a\":1,}"),
            (typeof(Tree), "{\"kids\":["),
            (typeof(Tree), "{\"counts\":{"),
            (typeof(Tree), "{\"rows\":[[1,2,]]}"),
            (typeof(List<List<List<JsonElement>>>), deep),
        ];

        foreach ((Type type, string text) in cases)
        {
            MethodInfo read = typeof(JsonReaderParityTests).GetMethod(nameof(MalformedIsJsonException), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type);

            read.Invoke(null, [text]);
        }
    }

    private static void MalformedIsJsonException<T>(string text)
    {
        byte[] utf8 = JsonBytes.Of(text);

        Assert.ThrowsAny<JsonException>(() => Mapper<T>.Map(Json.From(text)));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<T>(utf8));
        Assert.ThrowsAny<JsonException>(() => Mapper<T>.Map(Json.From(new MemoryStream(utf8))));
    }

    [Fact]
    public void TextThatIsBadlyFormedAndHoldsAValueThatCannotBeReadIsTheDocumentsJsonExceptionEitherWay()
    {
        // The document reports the bad JSON before it reads any value.
        string[] texts = ["{\"id\":\"x\",", "{\"id\":\"x\"} tail", "[{\"id\":\"x\"},", "{\"id\":\"x\",\"name\":}"];

        foreach (string text in texts)
        {
            byte[] utf8 = JsonBytes.Of(text);
            JsonOutcome parsed = JsonParity.Parsed<Leaf>(utf8);

            Assert.True(parsed.Error!.EndsWith("JsonReaderException", StringComparison.Ordinal) || parsed.Error.EndsWith("JsonException", StringComparison.Ordinal), parsed.Error);
            Assert.Equal(parsed, JsonParity.Reader<Leaf>(utf8));
            Assert.Equal(JsonParity.ParsedAll<Leaf>(utf8), JsonParity.ReaderAll<Leaf>(utf8));
        }
    }

    [Fact]
    public void ANameThatIsEscapedOrSplitIsFoundAsItIsFromTheDocument()
    {
        string[] texts =
        [
            "{\"\\u0069d\":5}", "{\"i\\u0064\":5}", "{\"\\u0049d\":5,\"\\u0069d\":6}", "{\"na\\u006De\":\"x\"}", "{\"\\u006e\\u0061\\u006d\\u0065\":\"y\"}",
            "{\"nam\\\\e\":\"y\"}", "{\"name\":\"a\",\"na\\u006de\":\"b\"}", "{\"Name\":\"A\",\"name\":\"b\"}", "{\"name\":\"b\",\"Name\":\"A\"}",
            "{\"name\":null,\"Name\":\"A\"}", "{\"Name\":\"A\",\"name\":null}", "{\"id\":null,\"id\":2}", "{\"id\":1,\"id\":2}",
        ];

        foreach (string text in texts)
        {
            byte[] utf8 = JsonBytes.Of(text);

            Assert.Equal(JsonParity.Parsed<Leaf>(utf8), JsonParity.Reader<Leaf>(utf8));
        }
    }

    public sealed class Clash
    {
        public int X { get; set; }

        [JsonPropertyName("x")]
        public string? Y { get; set; }
    }

    public sealed class Sorted
    {
        public SortedDictionary<string, int>? Map { get; set; }

        public int Id { get; set; }
    }

    [Fact]
    public void ATypeThatTheReaderCannotBuildIsReadFromTheDocument()
    {
        Assert.False(JsonParity.ReadsFromTheReader(typeof(Clash)));
        Assert.False(JsonParity.ReadsFromTheReader(typeof(Sorted)));
        Assert.False(JsonParity.ReadsFromTheReader(typeof(Dictionary<int, string>)));

        byte[] utf8 = JsonBytes.Of("""{"x":5,"id":2,"map":{"a":1}}""");

        Assert.Equal(JsonParity.Parsed<Clash>(utf8), JsonParity.Reader<Clash>(utf8));
        Assert.Equal(JsonParity.Parsed<Sorted>(utf8), JsonParity.Reader<Sorted>(utf8));
        Assert.Equal(JsonParity.ParsedAll<Sorted>(JsonBytes.Of("[{\"id\":2}]")), JsonParity.ReaderAll<Sorted>(JsonBytes.Of("[{\"id\":2}]")));
        Assert.Equal("InvalidOperationException", JsonParity.Reader<Sorted>(utf8).Error![(JsonParity.Reader<Sorted>(utf8).Error!.LastIndexOf('.') + 1)..]);
    }

    [Fact]
    public void TextThatIsNotValidUtf8OrUtf16IsReadAsItIsFromTheDocument()
    {
        byte[][] texts =
        [
            [.. "{\"name\":\"a"u8, 0xC3, 0x28, .. "b\"}"u8],
            [.. "{\"name\":\"a"u8, 0xFF, .. "\"}"u8],
            [.. "{\"na"u8, 0xC3, .. "me\":1}"u8],
            [.. "[\"a"u8, 0xE2, 0x82, .. "\"]"u8],
        ];

        foreach (byte[] utf8 in texts)
        {
            Assert.Equal(JsonParity.Parsed<Leaf>(utf8), JsonParity.Reader<Leaf>(utf8));
            Assert.Equal(JsonParity.ParsedAll<List<string>>(utf8), JsonParity.ReaderAll<List<string>>(utf8));
        }
    }

    [Fact]
    public void ManyThreadsReadDifferentOrdersAtOnce()
    {
        string[] orders =
        [
            """{"id":1,"name":"a","score":1.5,"flag":true}""",
            """{"flag":true,"score":1.5,"name":"a","id":1}""",
            """{"name":"a","extra":[1,2,{"x":null}],"id":1,"flag":true,"score":1.5}""",
            """{"Id":1,"Name":"a","Score":1.5,"Flag":true}""",
        ];

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, worker =>
        {
            for (int i = 0; i < 2000; i++)
            {
                Leaf read = Mapper<Leaf>.Map(Json.From(orders[(i + worker) % orders.Length]))!;

                Assert.Equal(1, read.Id);
                Assert.Equal("a", read.Name);
                Assert.Equal(1.5, read.Score);
                Assert.True(read.Flag);
            }
        });
    }

    [Fact]
    public void TextWithAHalfOfASurrogatePairIsReadAsItIsFromTheDocument()
    {
        string[] texts = ["\"\ud800\"", "{\"name\":\"a\udc00b\"}", "[\"\ud83d\"]", "{\"na\ud800me\":1}"];

        foreach (string text in texts)
        {
            JsonOutcome reader = JsonOutcome.Of(() => Mapper<object>.Map(Json.From(text)));
            JsonOutcome parsed = JsonOutcome.Of(() =>
            {
                using JsonDocument document = JsonDocument.Parse(text);
                return document.RootElement.Clone();
            });

            Assert.True(parsed == reader, $"{text}: {parsed} / {reader}");
        }
    }

    [Fact]
    public void ARepeatOrAWorseNameWhoseValueCannotBeReadIsReadAsTheDocumentReadsIt()
    {
        // The forward read stops at the value it cannot read; the document reads the one that wins, and the read is its.
        Assert.Equal(5, Mapper<Leaf>.Map(Json.From("{\"id\":\"x\",\"id\":5}"))!.Id);
        Assert.Equal(5, Mapper<Leaf>.Map(Json.From("{\"id\":\"oops\",\"Id\":5}"))!.Id);
        Assert.Equal(5, JsonSource.Default.Read<Leaf>("{\"id\":\"x\",\"Id\":5}"u8)!.Id);
        Assert.Equal(5, Mapper<Leaf>.Map(Json.From(new MemoryStream("{\"id\":\"x\",\"Id\":5}"u8.ToArray())))!.Id);
        Assert.Equal(5, Mapper<Leaf>.MapAll(Json.From("[{\"id\":\"x\",\"id\":5}]"))[0].Id);

        // A value that cannot be read, and is the last one, fails as the document fails.
        foreach (string text in new[] { "{\"id\":5,\"id\":\"x\"}", "{\"Id\":\"x\",\"id\":5}" })
        {
            byte[] utf8 = JsonBytes.Of(text);
            JsonOutcome parsed = JsonParity.Parsed<Leaf>(utf8);

            Assert.NotNull(parsed.Error);
            Assert.Equal(parsed, JsonParity.Reader<Leaf>(utf8));
            Assert.Equal(parsed, JsonOutcome.Of(() => Mapper<Leaf>.Map(Json.From(text))));
        }

        // The document reads the one that wins.
        using JsonDocument document = JsonDocument.Parse("{\"id\":\"x\",\"id\":5}");

        Assert.Equal(5, Mapper<Leaf>.Map(JsonSource.Default.Item(document.RootElement))!.Id);
    }

    [Fact]
    public void ANameWithHalfOfASurrogatePairIsAFailureThatIsTheDocumentsEitherWay()
    {
        const string Text = "{\"na\\ud800me\":1,\"id\":2}";
        byte[] utf8 = JsonBytes.Of(Text);
        JsonOutcome parsed = JsonParity.Parsed<Leaf>(utf8);

        Assert.Equal(typeof(DataException).FullName, parsed.Error);
        Assert.Equal(parsed, JsonParity.Reader<Leaf>(utf8));
        Assert.Equal(parsed, JsonOutcome.Of(() => Mapper<Leaf>.Map(Json.From(Text))));
        Assert.Equal(parsed, JsonOutcome.Of(() => Mapper<Leaf>.Map(Json.From(new MemoryStream(utf8)))));
    }

    [Fact]
    public void ARepeatedMemberIsTheLastThatIsNotNull()
    {
        Leaf last = Mapper<Leaf>.Map(Json.From("{\"id\":1,\"name\":\"a\",\"id\":2,\"name\":null,\"id\":null}"))!;

        Assert.Equal(2, last.Id);
        Assert.Equal("a", last.Name);
    }

    [Fact]
    public void ANullAmongTheRepeatsOfAMemberIsTheOneDifferenceBetweenTheTwoWays()
    {
        const string Text = "{\"id\":1,\"name\":\"a\",\"id\":null,\"name\":\"b\",\"name\":null}";

        // From the reader a null never replaces a value read earlier.
        Leaf forward = Mapper<Leaf>.Map(Json.From(Text))!;

        Assert.Equal(1, forward.Id);
        Assert.Equal("b", forward.Name);

        // In a document the last occurrence decides, and a null there means the member is missing.
        using JsonDocument document = JsonDocument.Parse(Text);
        Leaf parsed = Mapper<Leaf>.Map(JsonSource.Default.Item(document.RootElement))!;

        Assert.Equal(0, parsed.Id);
        Assert.Null(parsed.Name);
    }
}
