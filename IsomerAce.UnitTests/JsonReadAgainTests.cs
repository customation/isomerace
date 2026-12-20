using System.Data;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// A read from the reader that fails is read again from a document, whichever way the JSON came: from text, bytes, a
/// stream read as one value, or the elements of a stream. What the document gives is the answer, its result or its failure;
/// text that is not JSON is the reader's <see cref="JsonException"/>.
/// </summary>
public sealed class JsonReadAgainTests
{
    private static readonly int[] Blocks = [1, 3, 7, 4096];

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static List<T> Collect<T>(IAsyncEnumerable<T> items) => Gather(items).GetAwaiter().GetResult();

    private static async Task<List<T>> Gather<T>(IAsyncEnumerable<T> items)
    {
        List<T> all = [];

        await foreach (T item in items)
        {
            all.Add(item);
        }

        return all;
    }

    /// <summary>What reading <paramref name="text"/> as one object gives, by every way that reads it: text, bytes, and a stream in several block sizes.</summary>
    private static IEnumerable<(string Way, JsonOutcome Outcome)> ReadOne(string text)
    {
        byte[] utf8 = Bytes(text);

        yield return ("text", JsonOutcome.Of(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(text))));
        yield return ("bytes", JsonOutcome.Of(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>(utf8)));
        yield return ("stream", JsonOutcome.Of(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(new MemoryStream(utf8)))));

        foreach (int block in Blocks)
        {
            yield return ("stream of " + block, JsonOutcome.Of(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(new Blocks(utf8, block)))));
        }
    }

    /// <summary>What reading <paramref name="text"/> as the elements of an array gives, by every way that reads it.</summary>
    private static IEnumerable<(string Way, JsonOutcome Outcome)> ReadMany(string text)
    {
        byte[] utf8 = Bytes(text);

        yield return ("text", JsonOutcome.Of(() => Mapper<JsonReaderParityTests.Leaf>.MapAll(Json.From(text))));
        yield return ("bytes", JsonOutcome.Of(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(utf8)));

        foreach (int block in Blocks)
        {
            yield return ("elements of " + block, JsonOutcome.Of(() => Mapper<JsonReaderParityTests.Leaf>.Stream(Json.From(new Blocks(utf8, block))).ToList()));
            yield return ("async elements of " + block, JsonOutcome.Of(() => Collect(Mapper<JsonReaderParityTests.Leaf>.StreamAsync(Json.From(new Blocks(utf8, block))))));
        }
    }

    [Theory]
    [InlineData("""{"id":"x"}""")]
    [InlineData("""{"name":5}""")]
    [InlineData("""{"score":"1.5"}""")]
    [InlineData("""{"flag":1}""")]
    [InlineData("""{"id":5,"id":"x"}""")]
    [InlineData("""{"Id":"x","id":5}""")]
    [InlineData("""{"id":3000000000}""")]
    [InlineData("""[1]""")]
    [InlineData("""5""")]
    public void AValueThatCannotBeReadFailsWithTheMessageOfTheDocumentFromEveryWayOfReadingOne(string text)
    {
        JsonOutcome parsed = JsonParity.Parsed<JsonReaderParityTests.Leaf>(Bytes(text));

        Assert.NotNull(parsed.Error);

        foreach ((string way, JsonOutcome outcome) in ReadOne(text))
        {
            Assert.True(parsed == outcome, $"{way}: {outcome}\nparsed: {parsed}");
        }
    }

    [Fact]
    public void TheMessageIsTheOneThePageOfTheDocumentGives()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From("""{"id":"x"}""")));
        DataException fromBytes = Assert.Throws<DataException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>("""{"id":"x"}"""u8));
        DataException fromStream = Assert.Throws<DataException>(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(new MemoryStream(Bytes("""{"id":"x"}""")))));

        foreach (DataException error in new[] { failure, fromBytes, fromStream })
        {
            Assert.EndsWith("The requested operation requires an element of type 'Number', but the target element has type 'String'.", error.Message);
        }
    }

    [Theory]
    [InlineData("""[{"id":1},{"id":"x"}]""")]
    [InlineData("""[{"id":"x"},{"id":2}]""")]
    [InlineData("""[{"id":1},{"id":2,"score":"s"},{"id":3,"flag":7}]""")]
    [InlineData("""[{"id":1},{"Id":"x","id":5}]""")]
    [InlineData("""[1,2]""")]
    [InlineData("""[{"id":1},3]""")]
    [InlineData("""[{"id":1,"id":"x"}]""")]
    public void AnElementThatCannotBeReadFailsWithTheMessageOfTheDocumentFromEveryWayOfReadingMany(string text)
    {
        JsonOutcome parsed = JsonParity.ParsedAll<JsonReaderParityTests.Leaf>(Bytes(text));

        Assert.NotNull(parsed.Error);

        foreach ((string way, JsonOutcome outcome) in ReadMany(text))
        {
            Assert.True(parsed == outcome, $"{way}: {outcome}\nparsed: {parsed}");
        }
    }

    [Fact]
    public void ABetterNameThatFollowsAWorseOneWithABadValueIsReadFromEveryWay()
    {
        foreach ((string way, JsonOutcome outcome) in ReadOne("""{"id":"oops","Id":5}"""))
        {
            Assert.True(outcome.Value!.Contains("Id=5;", StringComparison.Ordinal), $"{way}: {outcome}");
        }

        foreach ((string way, JsonOutcome outcome) in ReadMany("""[{"id":1},{"id":"oops","Id":5},{"id":3}]"""))
        {
            string value = outcome.Value!;

            Assert.True(value.Contains("Id=1;", StringComparison.Ordinal) && value.Contains("Id=5;", StringComparison.Ordinal) && value.Contains("Id=3;", StringComparison.Ordinal), $"{way}: {outcome}");
        }

        Assert.Equal(5, Mapper<JsonReaderParityTests.Leaf>.Map(Json.From("""{"id":"oops","Id":5}"""))!.Id);
    }

    [Fact]
    public void AListIsReadAgainWhole()
    {
        // The second read gives the whole list, with the element that was read again among the others in their places.
        List<JsonReaderParityTests.Leaf> fromText = Mapper<JsonReaderParityTests.Leaf>.MapAll(Json.From("""[{"id":1},{"id":"x","Id":2},{"id":3,"name":"c"}]"""));
        List<JsonReaderParityTests.Leaf> fromBytes = JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>("""[{"id":1},{"id":"x","Id":2},{"id":3,"name":"c"}]"""u8);

        foreach (List<JsonReaderParityTests.Leaf> list in new[] { fromText, fromBytes })
        {
            Assert.Equal([1, 2, 3], list.Select(item => item.Id));
            Assert.Equal("c", list[2].Name);
        }
    }

    [Fact]
    public void ABytesReadThatFailsLeavesTheCallersBytesAsTheyWere()
    {
        byte[] utf8 = Bytes("""[{"id":1},{"id":"x","Id":2}]""");
        byte[] copy = [.. utf8];

        Assert.Equal([1, 2], JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(utf8).Select(item => item.Id));
        Assert.Equal(copy, utf8);
        Assert.Throws<DataException>(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(Bytes("""[{"id":1},{"id":"x"}]""")));
    }

    [Fact]
    public void ABytesReadWithAByteOrderMarkIsReadAgainWithoutIt()
    {
        byte[] marked = [0xEF, 0xBB, 0xBF, .. Bytes("""{"id":"oops","Id":5}""")];
        byte[] markedList = [0xEF, 0xBB, 0xBF, .. Bytes("""[{"id":"oops","Id":5}]""")];

        Assert.Equal(5, JsonSource.Default.Read<JsonReaderParityTests.Leaf>(marked)!.Id);
        Assert.Equal(5, Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(new MemoryStream(marked)))!.Id);
        Assert.Equal(5, JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(markedList)[0].Id);
        Assert.Equal(5, Mapper<JsonReaderParityTests.Leaf>.Stream(Json.From(new Blocks(markedList, 3))).Single().Id);
    }

    [Fact]
    public void ElementsThatAreReadAgainDoNotDisturbTheOnesBeforeAndAfterThem()
    {
        string text = """[{"id":1,"name":"first"},{"id":"x","Id":2,"name":"again"},{"id":3,"name":"last"}]""";

        foreach (int block in Blocks)
        {
            List<JsonReaderParityTests.Leaf> items = Mapper<JsonReaderParityTests.Leaf>.Stream(Json.From(new Blocks(Bytes(text), block))).ToList();
            List<JsonReaderParityTests.Leaf> asynchronous = Collect(Mapper<JsonReaderParityTests.Leaf>.StreamAsync(Json.From(new Blocks(Bytes(text), block))));

            foreach (List<JsonReaderParityTests.Leaf> list in new[] { items, asynchronous })
            {
                Assert.Equal([1, 2, 3], list.Select(item => item.Id));
                Assert.Equal(["first", "again", "last"], list.Select(item => item.Name));
            }
        }
    }

    [Fact]
    public void AnElementThatFailsEndsTheEnumerationAndLeavesTheElementsHandedOutAsTheyWere()
    {
        foreach (int block in Blocks)
        {
            using IEnumerator<JsonReaderParityTests.Leaf> items = Mapper<JsonReaderParityTests.Leaf>.Stream(Json.From(new Blocks(Bytes("""[{"id":1,"name":"a"},{"id":"x"},{"id":3,"name":"c"}]"""), block))).GetEnumerator();

            Assert.True(items.MoveNext());
            JsonReaderParityTests.Leaf first = items.Current;

            DataException failure = Assert.Throws<DataException>(() => items.MoveNext());

            Assert.StartsWith("Property 'id' could not be read into Leaf.Id (Int32): ", failure.Message);
            Assert.EndsWith("The requested operation requires an element of type 'Number', but the target element has type 'String'.", failure.Message);

            // The enumeration is over: a caller that catches the failure and asks for more gets nothing, and what it had stays as it was.
            Assert.False(items.MoveNext());
            Assert.Equal(1, first.Id);
            Assert.Equal("a", first.Name);
        }
    }

    [Fact]
    public async Task AnElementThatFailsEndsTheAsynchronousEnumerationAndLeavesTheElementsHandedOutAsTheyWere()
    {
        foreach (int block in Blocks)
        {
            await using IAsyncEnumerator<JsonReaderParityTests.Leaf> items = Mapper<JsonReaderParityTests.Leaf>.StreamAsync(Json.From(new Blocks(Bytes("""[{"id":1,"name":"a"},{"id":"x"},{"id":3,"name":"c"}]"""), block))).GetAsyncEnumerator();

            Assert.True(await items.MoveNextAsync());
            JsonReaderParityTests.Leaf first = items.Current;

            DataException failure = await Assert.ThrowsAsync<DataException>(async () => await items.MoveNextAsync());

            Assert.StartsWith("Property 'id' could not be read into Leaf.Id (Int32): ", failure.Message);
            Assert.EndsWith("The requested operation requires an element of type 'Number', but the target element has type 'String'.", failure.Message);

            Assert.False(await items.MoveNextAsync());
            Assert.Equal(1, first.Id);
            Assert.Equal("a", first.Name);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"id":1""")]
    [InlineData("""{"id":"x",""")]
    [InlineData("""{"id":"x"} tail""")]
    [InlineData("""{"id":1,}""")]
    [InlineData("""{"id":"x","name":}""")]
    [InlineData("""{"id":1} {"id":2}""")]
    [InlineData("""{"id":"x","Id":5""")]
    public void TextThatIsNotJsonIsAJsonExceptionFromEveryWayOfReadingOne(string text)
    {
        foreach ((string way, JsonOutcome outcome) in ReadOne(text))
        {
            Assert.True(outcome.Error is not null && outcome.Inner is null, $"{way}: {outcome}");
            Assert.False(outcome.Error!.EndsWith("DataException", StringComparison.Ordinal), $"{way}: {outcome}");
        }

        byte[] utf8 = Bytes(text);

        Assert.ThrowsAny<JsonException>(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(text)));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>(utf8));
        Assert.ThrowsAny<JsonException>(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(new MemoryStream(utf8))));
    }

    [Theory]
    [InlineData("[")]
    [InlineData("""[{"id":1},""")]
    [InlineData("""[{"id":1},{"id":""")]
    [InlineData("""[{"id":1},]""")]
    [InlineData("""[{"id":1}] x""")]
    [InlineData("""[{"id":1}] [{"id":2}]""")]
    [InlineData("""[{"id":1},{"id":"x","Id":5},{"id":3,}]""")]
    public void TextThatIsNotJsonIsAJsonExceptionFromEveryWayOfReadingMany(string text)
    {
        foreach ((string way, JsonOutcome outcome) in ReadMany(text))
        {
            Assert.True(outcome.Error is not null && outcome.Inner is null, $"{way}: {outcome}");
            Assert.False(outcome.Error!.EndsWith("DataException", StringComparison.Ordinal), $"{way}: {outcome}");
        }

        byte[] utf8 = Bytes(text);

        Assert.ThrowsAny<JsonException>(() => Mapper<JsonReaderParityTests.Leaf>.MapAll(Json.From(text)));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(utf8));
    }

    [Fact]
    public void AnElementThatCannotBeReadComesBeforeTheEndOfAStreamThatIsNotJson()
    {
        const string Text = """[{"id":"x"},""";

        // Text and bytes are one document, and its JSON is refused first; a stream is read to the element, which is reported when it is reached.
        Assert.ThrowsAny<JsonException>(() => Mapper<JsonReaderParityTests.Leaf>.MapAll(Json.From(Text)));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(Bytes(Text)));

        foreach (int block in Blocks)
        {
            DataException failure = Assert.Throws<DataException>(() => Mapper<JsonReaderParityTests.Leaf>.Stream(Json.From(new Blocks(Bytes(Text), block))).ToList());

            Assert.EndsWith("The requested operation requires an element of type 'Number', but the target element has type 'String'.", failure.Message);
        }
    }

    [Fact]
    public void TheJsonExceptionOfTextThatIsNotJsonIsTheOneTheDocumentThrows()
    {
        foreach (string text in new[] { "{\"id\":1,}", "{\"id\":\"x\",", "{\"id\":\"x\"} tail", "{\"id\":1} {}" })
        {
            JsonException expected = Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(text));

            Assert.Equal(expected.Message, Assert.ThrowsAny<JsonException>(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(text))).Message);
            Assert.Equal(expected.Message, Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>(Bytes(text))).Message);
            Assert.Equal(expected.Message, Assert.ThrowsAny<JsonException>(() => Mapper<JsonReaderParityTests.Leaf>.Map(Json.From(new MemoryStream(Bytes(text))))).Message);
        }
    }

    [Fact]
    public void ARootThatIsNotAnArrayIsTheSameInvalidOperationFromEveryWayOfReadingMany()
    {
        JsonOutcome expected = JsonParity.ParsedAll<JsonReaderParityTests.Leaf>(Bytes("""{"id":"x"}"""));

        Assert.Equal(typeof(InvalidOperationException).FullName, expected.Error);

        foreach ((string way, JsonOutcome outcome) in ReadMany("""{"id":"x"}""").Where(way => !way.Way.Contains("elements", StringComparison.Ordinal)))
        {
            Assert.True(expected == outcome, way);
        }
    }

    public sealed class Counting
    {
        public static int Sets;

        public int A
        {
            set
            {
                Sets++;

                if (value == 13)
                {
                    throw new ArgumentException("thirteen");
                }
            }
        }
    }

    [Fact]
    public void ASetterThatThrowsIsEnteredOnceByTheForwardReadAndOnceByTheDocument()
    {
        Counting.Sets = 0;
        Assert.ThrowsAny<Exception>(() => Mapper<Counting>.Map(Json.From("""{"a":13}""")));
        Assert.Equal(2, Counting.Sets);

        Counting.Sets = 0;
        Mapper<Counting>.Map(Json.From("""{"a":1}"""));
        Assert.Equal(1, Counting.Sets);
    }

    [Fact]
    public void ARootThatIsNotAnArrayIsWordedByAStreamAsWhatTheDocumentStartsWith()
    {
        InvalidOperationException fromStream = Assert.Throws<InvalidOperationException>(() => Mapper<int>.Stream(Json.From(new MemoryStream(Bytes("5")))).ToList());
        InvalidOperationException fromBytes = Assert.Throws<InvalidOperationException>(() => JsonSource.Default.ReadAll<int>(Bytes("5")));

        Assert.Contains("the document starts with a JSON number", fromStream.Message, StringComparison.Ordinal);
        Assert.Contains("the document holds a JSON number", fromBytes.Message, StringComparison.Ordinal);
    }
}
