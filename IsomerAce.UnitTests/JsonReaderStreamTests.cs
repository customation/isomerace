using System.Data;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// Text, bytes and streams read from the reader: a stream read one element at a time, whatever blocks it comes in,
/// a byte order mark, content after the value, and an end that comes too early.
/// </summary>
public sealed class JsonReaderStreamTests
{
    private static readonly int[] Blocks = [1, 2, 3, 5, 7, 13, 64, 4096];

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] WithMark(string text) => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)];

    [Fact]
    public void ElementsAreTheSameInEveryBlockSizeAsFromTheDocument()
    {
        foreach (Type type in new[] { typeof(JsonReaderParityTests.Leaf), typeof(JsonReaderParityTests.Tree), typeof(JsonReaderParityTests.Wide) })
        {
            JsonGenerator generator = new(21);

            for (int i = 0; i < 40; i++)
            {
                byte[] utf8 = Bytes(generator.Array(type, 1 + i % 5, i % 2));

                foreach (int block in Blocks)
                {
                    if (type == typeof(JsonReaderParityTests.Leaf))
                    {
                        Assert.Equal(JsonParity.ParsedAll<JsonReaderParityTests.Leaf>(utf8), JsonParity.Streamed<JsonReaderParityTests.Leaf>(utf8, block));
                        Assert.Equal(JsonParity.ParsedAll<JsonReaderParityTests.Leaf>(utf8), JsonParity.StreamedAsync<JsonReaderParityTests.Leaf>(utf8, block));
                    }
                    else if (type == typeof(JsonReaderParityTests.Tree))
                    {
                        Assert.Equal(JsonParity.ParsedAll<JsonReaderParityTests.Tree>(utf8), JsonParity.Streamed<JsonReaderParityTests.Tree>(utf8, block));
                    }
                    else
                    {
                        Assert.Equal(JsonParity.ParsedAll<JsonReaderParityTests.Wide>(utf8), JsonParity.StreamedAsync<JsonReaderParityTests.Wide>(utf8, block));
                    }
                }
            }
        }
    }

    [Fact]
    public void ASmallDocumentIsSplitAtEveryBytePosition()
    {
        string text = """
            [ {"id":1,"name":"caf\u00e9 \"x\"","score":1.5e2,"flag":true},
              {"id":2,"name":"日本語 [not an array] }{","score":-0.5,"flag":false}, {"id":3},
              {"id":-4,"name":null} , {} ]
            """;
        byte[] utf8 = Bytes(text);
        string expected = JsonParity.ReaderAll<JsonReaderParityTests.Leaf>(utf8).Value!;

        for (int split = 0; split <= utf8.Length; split++)
        {
            byte[] first = utf8.Take(split).ToArray();
            byte[] second = utf8.Skip(split).ToArray();

            // A stream that hands over the first part, then the rest, one read each.
            JsonOutcome sync = JsonOutcome.Of(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(new Parts(first, second)).ToList());
            JsonOutcome asynchronous = JsonOutcome.Of(() => Collect(JsonSource.Default.ReadAllAsync<JsonReaderParityTests.Leaf>(new Parts(first, second))));

            Assert.Equal(expected, sync.Value);
            Assert.Equal(expected, asynchronous.Value);
        }
    }

    [Fact]
    public void StreamsThatGiveOddSizesAreRead()
    {
        JsonGenerator generator = new(33);
        byte[] utf8 = Bytes(generator.Array(typeof(JsonReaderParityTests.Tree), 6, 0));
        JsonOutcome expected = JsonParity.ParsedAll<JsonReaderParityTests.Tree>(utf8);

        foreach (int size in new[] { 1, 2, 3, 4, 5, 6, 7, 9, 11, 16, 17, 31, 100, 1000, 16383, 16384, 16385, 100000 })
        {
            Assert.Equal(expected, JsonParity.Streamed<JsonReaderParityTests.Tree>(utf8, size));
            Assert.Equal(expected, JsonParity.StreamedAsync<JsonReaderParityTests.Tree>(utf8, size));
        }
    }

    [Fact]
    public void AnElementLargerThanTheBufferIsRead()
    {
        string name = new('x', 100_000);
        string text = "[{\"id\":1,\"name\":\"" + name + "\"},{\"id\":2,\"name\":\"y\"}]";

        foreach (int block in new[] { 1000, 4096, 50_000 })
        {
            List<JsonReaderParityTests.Leaf> items = JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(new Blocks(Bytes(text), block)).ToList();

            Assert.Equal(2, items.Count);
            Assert.Equal(name, items[0].Name);
            Assert.Equal(2, items[1].Id);
        }
    }

    [Fact]
    public void AByteOrderMarkIsPassedOverInStreamsAndBytesAndIsNotInText()
    {
        byte[] marked = WithMark("""[{"id":1},{"id":2}]""");

        foreach (int block in Blocks)
        {
            Assert.Equal([1, 2], JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(new Blocks(marked, block)).Select(item => item.Id));
        }

        Assert.Equal([1, 2], JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(marked).Select(item => item.Id));
        Assert.Equal(1, JsonSource.Default.Read<JsonReaderParityTests.Leaf>(WithMark("""{"id":1}"""))!.Id);
        Assert.Equal(1, JsonSource.Default.Read<JsonReaderParityTests.Leaf>(new MemoryStream(WithMark("""{"id":1}""")))!.Id);
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>("\uFEFF{\"id\":1}"));
    }

    [Fact]
    public void ContentAfterTheValueIsAJsonException()
    {
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>("""{"id":1} x"""));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>("""{"id":1} {"id":2}"""u8));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<int>(new MemoryStream(Bytes("1 2"))));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<int>("[1] 2"));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<int>("[1]]"u8));
        Assert.Equal(1, JsonSource.Default.Read<JsonReaderParityTests.Leaf>("{\"id\":1}  \r\n\t ")!.Id);

        foreach (int block in Blocks)
        {
            Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<int>(new Blocks(Bytes("[1,2] x"), block)).ToList());
            Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<int>(new Blocks(Bytes("[1,2] [3]"), block)).ToList());
            Assert.Equal([1, 2], JsonSource.Default.ReadAll<int>(new Blocks(Bytes("[1,2] \n "), block)));
        }
    }

    [Fact]
    public void AnEndThatComesTooEarlyIsAJsonExceptionAfterTheElementsBeforeIt()
    {
        foreach (int block in Blocks)
        {
            List<int> seen = [];

            Assert.ThrowsAny<JsonException>(() =>
            {
                foreach (int item in JsonSource.Default.ReadAll<int>(new Blocks(Bytes("[1,2,3"), block)))
                {
                    seen.Add(item);
                }
            });

            Assert.Equal([1, 2], seen.Take(2));
            Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(new Blocks(Bytes("""[{"id":1},{"id":"""), block)).ToList());
            Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(new Blocks(Bytes("["), block)).ToList());
            Assert.ThrowsAny<JsonException>(() => JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(new Blocks([], block)).ToList());
        }

        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>(new MemoryStream(Bytes("""{"id":"""))));
        Assert.ThrowsAny<JsonException>(() => JsonSource.Default.Read<JsonReaderParityTests.Leaf>(new MemoryStream([])));
    }

    [Fact]
    public void ADocumentThatIsNotAnArrayIsSaidSo()
    {
        InvalidOperationException fromStream = Assert.Throws<InvalidOperationException>(
            () => JsonSource.Default.ReadAll<int>(new Blocks(Bytes("""{"a":1}"""), 3)).ToList());
        InvalidOperationException fromText = Assert.Throws<InvalidOperationException>(() => JsonSource.Default.ReadAll<int>("""{"a":1}"""));
        InvalidOperationException fromNumber = Assert.Throws<InvalidOperationException>(() => JsonSource.Default.ReadAll<int>("5"u8));

        Assert.Equal("ReadAll reads the elements of a JSON array, and the document starts with a JSON object. Use Read for a single value.", fromStream.Message);
        Assert.Equal("ReadAll reads the elements of a JSON array, and the document holds a JSON object. Use Read for a single value.", fromText.Message);
        Assert.Equal("ReadAll reads the elements of a JSON array, and the document holds a JSON number. Use Read for a single value.", fromNumber.Message);
    }

    [Fact]
    public void AnElementThatCannotBeReadIsNamedByItsPlaceInEveryBlockSize()
    {
        foreach (int block in Blocks)
        {
            DataException failure = Assert.Throws<DataException>(
                () => JsonSource.Default.ReadAll<int>(new Blocks(Bytes("""[1,2,"x",4]"""), block)).ToList());

            Assert.StartsWith("Element 2 of the JSON array could not be read into Int32: ", failure.Message);
        }

        DataException fromText = Assert.Throws<DataException>(() => JsonSource.Default.ReadAll<int>("""[1,2,"x",4]"""));
        Assert.StartsWith("Element 2 of the JSON array could not be read into Int32: ", fromText.Message);
    }

    [Fact]
    public void TheElementsBeforeAFailureAreGivenBeforeIt()
    {
        List<int> seen = [];

        Assert.Throws<DataException>(() =>
        {
            foreach (int item in JsonSource.Default.ReadAll<int>(new Blocks(Bytes("""[1,2,"x",4]"""), 4)))
            {
                seen.Add(item);
            }
        });

        Assert.Equal([1, 2], seen);
    }

    [Fact]
    public async Task ACancelledReadStopsAtTheNextWait()
    {
        using CancellationTokenSource cancel = new();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (int item in JsonSource.Default.ReadAllAsync<int>(new Blocks(Bytes("[1,2,3]"), 1), cancel.Token))
            {
                Assert.True(item > 0);
            }
        });
    }

    [Fact]
    public void TheStreamIsReadToItsEndAndNotClosed()
    {
        using MemoryStream stream = new(Bytes("""{"id":3}"""));

        Assert.Equal(3, JsonSource.Default.Read<JsonReaderParityTests.Leaf>(stream)!.Id);
        Assert.True(stream.CanRead);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void ASingleValueFromAStreamIsTheSameInEveryBlockSize()
    {
        JsonGenerator generator = new(44);

        for (int i = 0; i < 30; i++)
        {
            byte[] utf8 = Bytes(generator.Object(typeof(JsonReaderParityTests.Tree), 3, 0));
            JsonOutcome expected = JsonParity.Parsed<JsonReaderParityTests.Tree>(utf8);

            foreach (int block in Blocks)
            {
                Assert.Equal(expected, JsonOutcome.Of(() => JsonSource.Default.Read<JsonReaderParityTests.Tree>(new Blocks(utf8, block))));
            }
        }
    }

    [Fact]
    public void TextWithCharactersOutsideTheBasicPlaneIsReadAsBytesAre()
    {
        string text = "[{\"id\":1,\"name\":\"emoji \U0001F600 \U0001F9D1\u200D\U0001F680 caf\u00e9\"}]";

        Assert.Equal("emoji \U0001F600 \U0001F9D1\u200D\U0001F680 caf\u00e9", JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(text)[0].Name);
        Assert.Equal("emoji \U0001F600 \U0001F9D1\u200D\U0001F680 caf\u00e9", JsonSource.Default.ReadAll<JsonReaderParityTests.Leaf>(Bytes(text))[0].Name);
    }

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

    /// <summary>A stream that gives its first part in one read, its second in another, and the end.</summary>
    private sealed class Parts(byte[] first, byte[] second) : Stream
    {
        private int _part;
        private int _at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => first.Length + second.Length;

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            byte[] part = _part == 0 ? first : second;

            while (_at >= part.Length && _part < 1)
            {
                _part++;
                _at = 0;
                part = second;
            }

            int given = Math.Min(count, part.Length - _at);
            Array.Copy(part, _at, buffer, offset, given);
            _at += given;

            // The end of the first part is the end of a read, not of the stream.
            if (_at >= part.Length && _part == 0)
            {
                _part = 1;
                _at = 0;
            }

            return given;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
