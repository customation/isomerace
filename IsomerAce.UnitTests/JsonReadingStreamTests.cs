using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>Reading a top-level array element by element from text, bytes and streams.</summary>
public sealed class JsonReadingStreamTests
{
    private static readonly JsonSource Source = new();

    private static readonly int[] BlockSizes = [1, 2, 3, 5, 7, 13, 64, 4096];

    public sealed class Item
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public string[] Tags { get; set; } = [];

        public double Score { get; set; }

        public bool Flag { get; set; }

        public string? Note { get; set; }

        public Item? Inner { get; set; }
    }

    /// <summary>A stream that gives at most a chosen number of bytes for each read, and records what was asked of it.</summary>
    private sealed class Blocks(byte[] data, int size) : Stream
    {
        private int _position;

        public int Reads { get; private set; }

        public int BytesRead => _position;

        public bool Disposed { get; private set; }

        public override bool CanRead => !Disposed;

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
            Reads++;
            int count2 = Math.Min(Math.Min(size, count), data.Length - _position);
            Array.Copy(data, _position, buffer, offset, count2);
            _position += count2;
            return count2;
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            return Read(buffer, offset, count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private static readonly string[] Names =
    [
        "plain",
        "café åøæ",
        "日本語 text",
        "emoji \U0001F600 and \U0001F9D1‍\U0001F680",
        "quote \" backslash \\ slash / tab \t newline \n return \r",
        "control \u0001 \u001f end",
        "",
    ];

    private static List<Item> Items(int count)
    {
        List<Item> items = [];

        for (int i = 0; i < count; i++)
        {
            items.Add(new Item
            {
                Id = i,
                Name = Names[i % Names.Length],
                Tags = [.. Names.Take(i % 4)],
                Score = i * 1.25 - 1e-7 * i,
                Flag = i % 2 == 0,
                Note = i % 3 == 0 ? null : "n" + i,
                Inner = i % 5 == 0 ? new Item { Id = -i, Name = Names[(i + 1) % Names.Length] } : null,
            });
        }

        return items;
    }

    private static byte[] Document(List<Item> items, bool indented, bool relaxed, bool bom = false)
    {
        JsonSerializerOptions options = new()
        {
            WriteIndented = indented,
            Encoder = relaxed ? JavaScriptEncoder.UnsafeRelaxedJsonEscaping : JavaScriptEncoder.Default,
        };

        byte[] body = JsonSerializer.SerializeToUtf8Bytes(items, options);
        return bom ? [0xEF, 0xBB, 0xBF, .. body] : body;
    }

    private static string Text(IEnumerable<Item> items) => JsonSerializer.Serialize(items);

    private static async Task<List<T>> Collect<T>(IAsyncEnumerable<T> items)
    {
        List<T> list = [];

        await foreach (T item in items)
        {
            list.Add(item);
        }

        return list;
    }

    [Fact]
    public void TheDocumentsOfTheTestsHaveMultiByteCharactersAndEscapes()
    {
        byte[] raw = Document(Items(20), false, relaxed: true);
        byte[] escaped = Document(Items(20), false, relaxed: false);

        Assert.Contains(raw, value => value >= 0x80);
        Assert.DoesNotContain(escaped, value => value >= 0x80);
        Assert.Contains("\\u", Encoding.UTF8.GetString(escaped));
        Assert.Contains("\\n", Encoding.UTF8.GetString(raw));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void EveryBlockSizeGivesTheElementsOfTheWholeDocument(bool indented, bool relaxed)
    {
        List<Item> items = Items(40);
        byte[] bytes = Document(items, indented, relaxed);
        string expected = Text(JsonSerializer.Deserialize<List<Item>>(bytes)!);

        foreach (int size in BlockSizes)
        {
            using Blocks stream = new(bytes, size);

            Assert.Equal(expected, Text(Source.ReadAll<Item>(stream)));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EveryBlockSizeGivesTheElementsOfTheWholeDocumentWhenReadAsynchronously(bool indented, bool relaxed)
    {
        List<Item> items = Items(40);
        byte[] bytes = Document(items, indented, relaxed);
        string expected = Text(JsonSerializer.Deserialize<List<Item>>(bytes)!);

        foreach (int size in BlockSizes)
        {
            using Blocks stream = new(bytes, size);

            Assert.Equal(expected, Text(await Collect(Source.ReadAllAsync<Item>(stream))));
        }
    }

    [Fact]
    public void ABoundaryAtEveryBytePositionOfADocumentGivesTheSameElements()
    {
        byte[] bytes = Document(Items(6), indented: true, relaxed: true);
        string expected = Text(JsonSerializer.Deserialize<List<Item>>(bytes)!);

        // One block of every length from the start, then the rest in one: a boundary falls on every byte of the document.
        for (int first = 1; first < bytes.Length; first++)
        {
            using SplitStream stream = new(bytes, first);

            Assert.Equal(expected, Text(Source.ReadAll<Item>(stream)));
        }
    }

    /// <summary>A stream that gives the first <c>split</c> bytes in one read, then single blocks of three.</summary>
    private sealed class SplitStream(byte[] data, int split) : Stream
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
            int limit = _position < split ? split - _position : data.Length - _position;
            int taken = Math.Min(Math.Min(limit, count), data.Length - _position);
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

    [Fact]
    public void ABoundaryInsideEveryKindOfTokenIsHandled()
    {
        // Numbers, literals, strings with escapes and multi-byte characters, between a comma and a value, inside white space.
        string json = "[ 12 , -0.5e+3 , true , false , null , \"a\\\"b\\u00e9\\n\" , \"é日\U0001F600\" , [ 1 , [ 2 ] ] , { \"k\" : [ ] } ,\n\t\r  7 ]  \n ";
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        string expected = JsonSerializer.Serialize(JsonSerializer.Deserialize<List<JsonElement>>(bytes)!);

        foreach (int size in BlockSizes)
        {
            using Blocks stream = new(bytes, size);

            Assert.Equal(expected, JsonSerializer.Serialize(Source.ReadAll<JsonElement>(stream)));
        }
    }

    [Fact]
    public void AByteOrderMarkAtTheStartIsSkippedWhateverTheBlockSize()
    {
        byte[] bytes = Document(Items(10), false, relaxed: true, bom: true);
        string expected = Text(Items(10));

        foreach (int size in new[] { 1, 2, 3, 4, 100 })
        {
            using Blocks stream = new(bytes, size);

            Assert.Equal(expected, Text(Source.ReadAll<Item>(stream)));
        }
    }

    [Fact]
    public async Task AByteOrderMarkIsSkippedWhenReadAsynchronouslyToo()
    {
        byte[] bytes = Document(Items(10), false, relaxed: true, bom: true);

        foreach (int size in new[] { 1, 2, 3, 4, 100 })
        {
            using Blocks stream = new(bytes, size);

            Assert.Equal(Text(Items(10)), Text(await Collect(Source.ReadAllAsync<Item>(stream))));
        }
    }

    [Fact]
    public void AnElementLargerThanTheFirstBufferIsReadWhole()
    {
        List<Item> items = Items(5);
        items[2].Name = new string('x', 100_000) + "é" + new string('y', 70_000);
        items[3].Tags = [.. Enumerable.Range(0, 5000).Select(number => "tag" + number)];
        byte[] bytes = Document(items, false, relaxed: true);

        foreach (int size in new[] { 1000, 4096, 100_000 })
        {
            using Blocks stream = new(bytes, size);
            List<Item> read = [.. Source.ReadAll<Item>(stream)];

            Assert.Equal(Text(items), Text(read));
        }
    }

    [Fact]
    public async Task AnElementLargerThanTheFirstBufferIsReadWholeWhenReadAsynchronously()
    {
        List<Item> items = Items(3);
        items[1].Name = new string('x', 200_000);
        byte[] bytes = Document(items, false, relaxed: true);
        using Blocks stream = new(bytes, 4096);

        Assert.Equal(Text(items), Text(await Collect(Source.ReadAllAsync<Item>(stream))));
    }

    [Fact]
    public void ManyElementsAreReadInTheMemoryOfOneBlock()
    {
        List<Item> items = Items(20_000);
        byte[] bytes = Document(items, false, relaxed: true);
        using Blocks stream = new(bytes, 4096);
        int count = 0;
        long last = -1;

        foreach (Item item in Source.ReadAll<Item>(stream))
        {
            // What the stream has given is never far ahead of what has been handed out.
            Assert.True(stream.BytesRead - last < 4 * 16 * 1024 + 4096);
            last = stream.BytesRead;
            Assert.Equal(count++, item.Id);
        }

        Assert.Equal(20_000, count);
        Assert.True(bytes.Length > 1_000_000);
    }

    [Fact]
    public void AnEmptyArrayHasNoElements()
    {
        foreach (string json in new[] { "[]", "[ ]", "\n[\r\n\t]\n", " [ ] " })
        {
            foreach (int size in BlockSizes)
            {
                using Blocks stream = new(Encoding.UTF8.GetBytes(json), size);

                Assert.Empty(Source.ReadAll<Item>(stream));
            }
        }

        Assert.Empty(Source.ReadAll<Item>("[]"));
        Assert.Empty(Source.ReadAll<Item>("[]"u8));
    }

    [Fact]
    public void WhiteSpaceTrailingTheArrayIsAllowed()
    {
        foreach (int size in BlockSizes)
        {
            using Blocks stream = new("[1,2]  \r\n\t   \n"u8.ToArray(), size);

            Assert.Equal([1, 2], Source.ReadAll<int>(stream));
        }
    }

    [Fact]
    public void ARootThatIsNotAnArrayIsAnInvalidOperationThatNamesRead()
    {
        foreach (string json in new[] { "{}", "5", "\"x\"", "true", "null" })
        {
            foreach (int size in new[] { 1, 3, 4096 })
            {
                using Blocks stream = new(Encoding.UTF8.GetBytes(json), size);

                InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => Source.ReadAll<int>(stream).ToList());

                Assert.StartsWith("ReadAll reads the elements of a JSON array, and the document starts with a JSON ", failure.Message);
                Assert.EndsWith(" Use Read for a single value.", failure.Message);
            }
        }

        Assert.Equal(
            "ReadAll reads the elements of a JSON array, and the document holds a JSON object. Use Read for a single value.",
            Assert.Throws<InvalidOperationException>(() => Source.ReadAll<int>("{}")).Message);
        Assert.Equal(
            "ReadAll reads the elements of a JSON array, and the document holds a JSON null. Use Read for a single value.",
            Assert.Throws<InvalidOperationException>(() => Source.ReadAll<int>("null"u8)).Message);
    }

    [Fact]
    public void ContentAfterTheClosingBracketIsAJsonException()
    {
        foreach (string json in new[] { "[1] x", "[1][2]", "[1] 2", "[1],", "[1]\n{}", "[1]  \"" })
        {
            foreach (int size in BlockSizes)
            {
                using Blocks stream = new(Encoding.UTF8.GetBytes(json), size);
                List<int> handedOut = [];

                Assert.ThrowsAny<JsonException>(() =>
                {
                    foreach (int number in Source.ReadAll<int>(stream))
                    {
                        handedOut.Add(number);
                    }
                });

                Assert.Equal([1], handedOut);
            }

            Assert.ThrowsAny<JsonException>(() => Source.ReadAll<int>(json));
            Assert.ThrowsAny<JsonException>(() => Source.ReadAll<int>(Encoding.UTF8.GetBytes(json)));
        }
    }

    [Fact]
    public void JsonThatIsMalformedInTheMiddleHandsOutTheElementsBeforeIt()
    {
        foreach (string json in new[] { """[{"id":1},{"id":2},{"id":""", """[{"id":1},{"id":2},}""", """[{"id":1},{"id":2},{"id":3""", """[{"id":1},{"id":2} {"id":3}]""", """[{"id":1},{"id":2},tru]"""})
        {
            foreach (int size in BlockSizes)
            {
                using Blocks stream = new(Encoding.UTF8.GetBytes(json), size);
                List<int> handedOut = [];

                Assert.ThrowsAny<JsonException>(() =>
                {
                    foreach (Item item in Source.ReadAll<Item>(stream))
                    {
                        handedOut.Add(item.Id);
                    }
                });

                Assert.Equal([1, 2], handedOut);
            }
        }
    }

    [Fact]
    public void AnEmptyStreamIsAJsonException()
    {
        Assert.ThrowsAny<JsonException>(() => Source.ReadAll<int>(new MemoryStream()).ToList());
        Assert.ThrowsAny<JsonException>(() => Source.ReadAll<int>(new MemoryStream([0xEF, 0xBB, 0xBF])).ToList());
        Assert.ThrowsAny<JsonException>(() => Source.ReadAll<int>(new MemoryStream("   "u8.ToArray())).ToList());
    }

    [Fact]
    public void ADocumentThatIsCutOffIsAJsonExceptionAfterTheElementsBeforeIt()
    {
        // A number at the very end is not an element yet: it could go on.
        List<int> handedOut = [];

        Assert.ThrowsAny<JsonException>(() =>
        {
            foreach (int number in Source.ReadAll<int>(new MemoryStream("[1,2,3,"u8.ToArray())))
            {
                handedOut.Add(number);
            }
        });

        Assert.Equal([1, 2, 3], handedOut);
    }

    [Fact]
    public void NothingIsReadBeforeTheResultIsEnumerated()
    {
        using Blocks stream = new(Document(Items(10), false, relaxed: true), 100);

        IEnumerable<Item> items = Source.ReadAll<Item>(stream);

        Assert.Equal(0, stream.Reads);

        using IEnumerator<Item> enumerator = items.GetEnumerator();

        Assert.Equal(0, stream.Reads);
        Assert.True(enumerator.MoveNext());
        Assert.Equal(0, enumerator.Current.Id);
        Assert.True(stream.Reads > 0);
    }

    [Fact]
    public async Task NothingIsReadBeforeTheAsynchronousResultIsEnumerated()
    {
        using Blocks stream = new(Document(Items(10), false, relaxed: true), 100);

        IAsyncEnumerable<Item> items = Source.ReadAllAsync<Item>(stream);

        Assert.Equal(0, stream.Reads);

        await using IAsyncEnumerator<Item> enumerator = items.GetAsyncEnumerator();

        Assert.Equal(0, stream.Reads);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.True(stream.Reads > 0);
    }

    [Fact]
    public void ReadingTheFirstElementReadsNoMoreThanItNeeds()
    {
        byte[] bytes = Document(Items(20_000), false, relaxed: true);
        using Blocks stream = new(bytes, 4096);

        Assert.Equal(0, Source.ReadAll<Item>(stream).First().Id);
        Assert.True(stream.BytesRead < 32 * 1024);
    }

    [Fact]
    public void TheStreamIsLeftOpen()
    {
        using Blocks whole = new(Document(Items(5), false, relaxed: true), 50);
        using Blocks partial = new(Document(Items(5), false, relaxed: true), 50);

        Assert.Equal(5, Source.ReadAll<Item>(whole).Count());
        _ = Source.ReadAll<Item>(partial).First();
        Assert.False(whole.Disposed);
        Assert.False(partial.Disposed);
        Assert.True(whole.CanRead);

        using MemoryStream single = new("""{"id":1}"""u8.ToArray());
        Assert.Equal(1, Source.Read<Item>(single)!.Id);
        Assert.True(single.CanRead);
    }

    [Fact]
    public async Task TheStreamIsLeftOpenWhenReadAsynchronously()
    {
        using Blocks stream = new(Document(Items(5), false, relaxed: true), 50);

        Assert.Equal(5, (await Collect(Source.ReadAllAsync<Item>(stream))).Count);
        Assert.False(stream.Disposed);
    }

    [Fact]
    public async Task ACancelledTokenStopsTheAsynchronousRead()
    {
        using Blocks stream = new(Document(Items(100), false, relaxed: true), 100);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Collect(Source.ReadAllAsync<Item>(stream, cancellation.Token)));
        Assert.False(stream.Disposed);
    }

    [Fact]
    public async Task CancellingBetweenElementsStopsTheRead()
    {
        using Blocks stream = new(Document(Items(100), false, relaxed: true), 100);
        using CancellationTokenSource cancellation = new();
        int count = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (Item item in Source.ReadAllAsync<Item>(stream, cancellation.Token))
            {
                if (++count == 3)
                {
                    cancellation.Cancel();
                }
            }
        });

        Assert.Equal(3, count);
    }

    [Fact]
    public async Task ATokenGivenToWithCancellationStopsTheRead()
    {
        using Blocks stream = new(Document(Items(100), false, relaxed: true), 100);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (Item item in Source.ReadAllAsync<Item>(stream).WithCancellation(cancellation.Token))
            {
                Assert.Fail("nothing should be handed out");
            }
        });
    }

    [Fact]
    public async Task TheAsynchronousReadFailsLikeTheBlockingOneAfterTheElementsBeforeTheFailure()
    {
        List<int> handedOut = [];

        await Assert.ThrowsAnyAsync<JsonException>(async () =>
        {
            await foreach (Item item in Source.ReadAllAsync<Item>(new MemoryStream("""[{"id":1},{"id":2},{"id":"""u8.ToArray())))
            {
                handedOut.Add(item.Id);
            }
        });

        Assert.Equal([1, 2], handedOut);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Collect(Source.ReadAllAsync<int>(new MemoryStream("{}"u8.ToArray()))));
    }

    [Fact]
    public void AnElementThatCannotBeReadFailsWhenItIsReachedAfterTheOnesBeforeIt()
    {
        List<int> handedOut = [];

        Assert.Throws<System.Data.DataException>(() =>
        {
            foreach (Item item in Source.ReadAll<Item>(new MemoryStream("""[{"id":1},{"id":"x"},{"id":3}]"""u8.ToArray())))
            {
                handedOut.Add(item.Id);
            }
        });

        Assert.Equal([1], handedOut);
    }

    [Fact]
    public void TheBytesAndTheTextGiveTheSameElementsAsTheStream()
    {
        List<Item> items = Items(30);
        byte[] bytes = Document(items, true, relaxed: true);
        string text = Encoding.UTF8.GetString(bytes);
        string expected = Text(JsonSerializer.Deserialize<List<Item>>(bytes)!);

        Assert.Equal(expected, Text(Source.ReadAll<Item>(text)));
        Assert.Equal(expected, Text(Source.ReadAll<Item>(bytes)));
        Assert.Equal(expected, Text(Source.ReadAll<Item>(new MemoryStream(bytes))));
        Assert.Equal(expected, Text(Json.ReadAll<Item>(text)));
        Assert.Equal(expected, Text(Json.ReadAll<Item>(bytes)));
        Assert.Equal(expected, Text(Json.ReadAll<Item>(new MemoryStream(bytes))));
    }

    [Fact]
    public async Task TheShortFormsAreTheSourcesMethods()
    {
        byte[] bytes = Document(Items(12), false, relaxed: true);

        Assert.Equal(Text(Items(12)), Text(await Collect(Json.ReadAllAsync<Item>(new MemoryStream(bytes)))));
        Assert.Equal(12, Json.Read<List<Item>>(bytes)!.Count);
        Assert.Equal(12, Json.Read<List<Item>>(new MemoryStream(bytes))!.Count);
        Assert.Equal(12, Json.Read<List<Item>>(Encoding.UTF8.GetString(bytes))!.Count);
        Assert.Equal(7, Json.Read<int>("7"));
    }

    [Fact]
    public void ABomIsSkippedInBytesAndInAStreamOfOneDocument()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. """{"id":4,"name":"é"}"""u8.ToArray()];

        Assert.Equal(4, Source.Read<Item>(bytes)!.Id);
        Assert.Equal(4, Source.Read<Item>(new MemoryStream(bytes))!.Id);
        Assert.Equal(1, Source.ReadAll<int>([0xEF, 0xBB, 0xBF, .. "[1]"u8.ToArray()]).Single());
    }

    [Fact]
    public void ASingleDocumentIsReadFromTextBytesAndAStream()
    {
        const string json = """{"id":3,"name":"é 😀","tags":["a"],"inner":{"id":4}}""";
        byte[] bytes = Encoding.UTF8.GetBytes(json);

        foreach (Item item in new[] { Source.Read<Item>(json)!, Source.Read<Item>(bytes)!, Source.Read<Item>(new MemoryStream(bytes))! })
        {
            Assert.Equal(3, item.Id);
            Assert.Equal("é \U0001F600", item.Name);
            Assert.Equal(["a"], item.Tags);
            Assert.Equal(4, item.Inner!.Id);
        }
    }

    [Fact]
    public void AListOrAnArrayAsTheRootIsReadWithReadToo()
    {
        Assert.Equal(3, Source.Read<List<Item>>("""[{"id":1},{"id":2},{"id":3}]""")!.Count);
        Assert.Equal([1, 2, 3], Source.Read<Item[]>("""[{"id":1},{"id":2},{"id":3}]""")!.Select(item => item.Id));
        Assert.Equal([1, 2], Source.ReadAll<List<int>>("[[1],[2]]").Select(list => list.Single()));
    }

    [Fact]
    public void ANullElementOfAnArrayIsNullWhereTheTypeHasANullAndAFailureWhereItHasNone()
    {
        Assert.Null(Source.ReadAll<Item>("[null]").Single());
        Assert.Throws<System.Data.DataException>(() => Source.ReadAll<int>("[1,null]"));
        Assert.Equal([1, null], Source.ReadAll<string>("""["1",null]""").Select(text => text == null ? (int?)null : int.Parse(text)));
    }
}
