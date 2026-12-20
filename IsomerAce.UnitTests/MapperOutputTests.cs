using System.Buffers;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using IsomerAce.Data;
using IsomerAce.Json;
using Microsoft.Data.Sqlite;
using static IsomerAce.UnitTests.FrontKit;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;
using LibraryTarget = IsomerAce.Json.JsonTarget;

/// <summary>
/// <c>Mapper.Write</c>, <c>WriteAll</c> and <c>WriteAllAsync</c> to each kind of output, with and without a
/// target, and what each gives back.
/// </summary>
public sealed class MapperOutputTests : IDisposable
{
    private static readonly Order One = new() { Id = 7, Customer = "Ada", Lines = [new Line { Id = 10, Product = "Anvil" }] };

    private const string OneText = """{"Id":7,"Customer":"Ada","Lines":[{"Id":10,"Product":"Anvil"}]}""";

    private const string OneWeb = """{"id":7,"customer":"Ada","lines":[{"id":10,"product":"Anvil"}]}""";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MapperOutputTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Item (Id integer primary key, Name text);
            insert into Item values (1, 'Anvil'), (2, null), (3, 'Rope');
            """);
    }

    public void Dispose() => _connection.Dispose();

    private DbDataReader Reader()
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name from Item order by Id";
        return command.ExecuteReader();
    }

    // ---- text and bytes -----------------------------------------------------------------------

    [Fact]
    public void TextIsWrittenWithTheDefaultTarget()
    {
        Assert.Equal(OneText, Mapper.Write(One, Json.ToText()));
        Assert.Equal(OneText, Mapper.Write(One, Json.ToText(null)));
        Assert.Equal(OneText, Mapper.Write(One, Json.ToText(LibraryTarget.Default)));
    }

    [Fact]
    public void TextIsWrittenWithATargetGiven()
    {
        Assert.Equal(OneWeb, Mapper.Write(One, Json.ToText(LibraryTarget.Web)));
        Assert.Equal("""{"Id":7,"Lines":[{"Id":10,"Product":"Anvil"}]}""", Mapper.Write(new Order { Id = 7, Lines = One.Lines }, Json.ToText(new LibraryTarget(null, omitNulls: true))));
    }

    [Fact]
    public void ManyItemsAreWrittenAsAnArray()
    {
        Assert.Equal($"[{OneText},{OneText}]", Mapper.WriteAll(new List<Order> { One, One }, Json.ToText()));
        Assert.Equal("[]", Mapper.WriteAll(new List<Order>(), Json.ToText()));
        Assert.Equal("[1,2,3]", Mapper.WriteAll(new[] { 1, 2, 3 }, Json.ToText()));
        Assert.Equal("[1,2]", Mapper.WriteAll(Enumerable.Range(1, 2), Json.ToText()));
    }

    [Fact]
    public void Utf8IsWrittenWithAndWithoutATarget()
    {
        Assert.Equal(Encoding.UTF8.GetBytes(OneText), Mapper.Write(One, Json.ToUtf8()));
        Assert.Equal(Encoding.UTF8.GetBytes(OneWeb), Mapper.Write(One, Json.ToUtf8(LibraryTarget.Web)));
        Assert.Equal(Encoding.UTF8.GetBytes($"[{OneText}]"), Mapper.WriteAll(new[] { One }, Json.ToUtf8()));
    }

    [Fact]
    public void TheArrayOfBytesIsNewForEachCall()
    {
        byte[] first = Mapper.Write(1, Json.ToUtf8());
        byte[] second = Mapper.Write(2, Json.ToUtf8());

        Assert.NotSame(first, second);
        Assert.Equal("1", Encoding.UTF8.GetString(first));
        Assert.Equal("2", Encoding.UTF8.GetString(second));
    }

    [Fact]
    public void AnyKindOfThingIsWrittenToText()
    {
        Assert.Equal("5", Mapper.Write(5, Json.ToText()));
        Assert.Equal("\"a\"", Mapper.Write("a", Json.ToText()));
        Assert.Equal("""["a",null]""", Mapper.Write(new List<string?> { "a", null }, Json.ToText()));
        Assert.Equal("""{"a":1}""", Mapper.Write(new Dictionary<string, int> { ["a"] = 1 }, Json.ToText()));
        Assert.Equal("null", Mapper.Write((Order?)null, Json.ToText()));
        Assert.Equal("""{"Id":1,"Name":"Anvil"}""", WriteRow());

        string WriteRow()
        {
            using DbDataReader reader = Reader();
            reader.Read();
            return Mapper.Write(reader, Json.ToText());
        }
    }

    [Fact]
    public void AnItemDeclaredAsObjectIsWrittenAsTheClassItIs()
        => Assert.Equal(OneText, Mapper.Write<object, string>(One, Json.ToText()));

    [Fact]
    public void TextAndBytesOutputsAreTheOnesTheTargetKeepsAndTheOtherOutputsAreMadeForEachCall()
    {
        LibraryTarget target = new();
        using MemoryStream stream = new();

        Assert.Same(Json.ToText(target), Json.ToText(target));
        Assert.Same(Json.ToUtf8(target), Json.ToUtf8(target));
        Assert.Same(Json.ToText(), Json.ToText(null));
        Assert.NotSame(Json.To(stream, target), Json.To(stream, target));
    }

    // ---- a stream and a buffer: what the call gives back is the count -------------------------

    [Fact]
    public void AStreamGetsTheJsonAndTheCountOfItemsComesBack()
    {
        using MemoryStream stream = new();

        long one = Mapper.Write(One, Json.To(stream));
        long many = Mapper.WriteAll(new[] { One, One, One }, Json.To(stream));

        Assert.Equal(1, one);
        Assert.Equal(3, many);
        Assert.Equal(OneText + $"[{OneText},{OneText},{OneText}]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void AStreamIsLeftOpenAndWhatWasInItStays()
    {
        MemoryStream stream = new();
        stream.Write([1, 2, 3], 0, 3);

        Mapper.Write(5, Json.To(stream));

        Assert.True(stream.CanWrite);
        Assert.Equal([1, 2, 3, (byte)'5'], stream.ToArray());
    }

    [Fact]
    public void AStreamIsWrittenWithATargetGiven()
    {
        using MemoryStream stream = new();

        Mapper.Write(One, Json.To(stream, LibraryTarget.Web));

        Assert.Equal(OneWeb, Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void ABufferWriterGetsTheJsonAndTheCountComesBack()
    {
        ByteBuffer buffer = new();

        long one = Mapper.Write(One, Json.To(buffer));
        long many = Mapper.WriteAll(new[] { 1, 2 }, Json.To(buffer, LibraryTarget.Web));

        Assert.Equal((1, 2), (one, many));
        Assert.Equal(OneText + "[1,2]", buffer.Text);
    }

    [Fact]
    public void AnOutputThatIsKeptServesManyCalls()
    {
        using MemoryStream stream = new();
        Output<long> output = Json.To(stream);

        Mapper.Write(1, output);
        Mapper.Write(2, output);
        Assert.Equal(1, Mapper.WriteAll(new[] { 3 }, output));

        Assert.Equal("12[3]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void AWriterOfTheCallersOwnIsWrittenToAndLeftAsItIs()
    {
        using MemoryStream stream = new();
        using Utf8JsonWriter writer = new(stream);

        long count = Mapper.WriteAll(new[] { One }, LibraryTarget.Default.To(writer));
        writer.Flush();

        Assert.Equal(1, count);
        Assert.Equal($"[{OneText}]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void ATargetsOutputIsMadeForAWriterAndGivesTheCount()
    {
        using MemoryStream stream = new();
        using Utf8JsonWriter writer = new(stream);
        LibraryTarget target = new(JsonNamingPolicy.CamelCase);

        Assert.Equal(1, Mapper.Write(One, target.To(writer)));
        writer.Flush();

        Assert.Equal(OneWeb, Encoding.UTF8.GetString(stream.ToArray()));
    }

    // ---- asynchronously -----------------------------------------------------------------------

    [Fact]
    public async Task ARemainingRowsOfAReaderAreWrittenToAStreamWithoutBlocking()
    {
        using MemoryStream stream = new();
        using DbDataReader reader = Reader();

        long count = await Mapper.WriteAllAsync(reader, Json.To(stream), CancellationToken.None);

        Assert.Equal(3, count);
        Assert.Equal("""[{"Id":1,"Name":"Anvil"},{"Id":2,"Name":null},{"Id":3,"Name":"Rope"}]""", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AnAsynchronousSequenceIsWrittenToAStream()
    {
        using MemoryStream stream = new();

        long count = await Mapper.WriteAllAsync(Async(new[] { One, One }), Json.To(stream, LibraryTarget.Web));

        Assert.Equal(2, count);
        Assert.Equal($"[{OneWeb},{OneWeb}]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AnAsynchronousWriteGivesTextAndBytesToo()
    {
        Assert.Equal($"[{OneText}]", await Mapper.WriteAllAsync(Async(new[] { One }), Json.ToText()));
        Assert.Equal(Encoding.UTF8.GetBytes("[1,2]"), await Mapper.WriteAllAsync(Async(new[] { 1, 2 }), Json.ToUtf8()));
        Assert.Equal("[]", await Mapper.WriteAllAsync(Async(Array.Empty<Order>()), Json.ToText()));
    }

    [Fact]
    public async Task ItemsInMemoryAreWrittenAsynchronouslyAsTheSynchronousCallWritesThem()
    {
        using MemoryStream stream = new();

        Assert.Equal(2, await Mapper.WriteAllAsync(new List<Order> { One, One }, Json.To(stream)));
        Assert.Equal($"[{OneText},{OneText}]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task ALargeResultIsSentToTheStreamAsItGrows()
    {
        CountingStream stream = new();
        IEnumerable<Order> many = Enumerable.Range(0, 2000).Select(id => new Order { Id = id, Customer = new string('x', 100) });

        await Mapper.WriteAllAsync(Async(many), Json.To(stream));

        // About 16 KB at a time, so a result of some 280 KB is more than a few writes.
        Assert.True(stream.Writes > 5, $"{stream.Writes} writes");
        Assert.True(stream.Largest < 64 * 1024, $"the largest write was {stream.Largest} bytes");
    }

    [Fact]
    public async Task AListInMemoryIsSentToTheStreamAsItGrowsWithoutBlocking()
    {
        CountingStream stream = new();
        List<Order> many = [.. Enumerable.Range(0, 2000).Select(id => new Order { Id = id, Customer = new string('x', 100) })];

        Assert.Equal(2000, await Mapper.WriteAllAsync(many, Json.To(stream)));

        Assert.True(stream.Writes > 5, $"{stream.Writes} writes");
        Assert.True(stream.Largest < 64 * 1024, $"the largest write was {stream.Largest} bytes");
        Assert.Equal(0, stream.SynchronousWrites);
    }

    [Fact]
    public async Task AListInMemoryWrittenAsynchronouslyGivesTheSameJsonAsTheSynchronousCall()
    {
        List<Order> many = [.. Enumerable.Range(0, 300).Select(id => new Order { Id = id, Customer = id % 7 == 0 ? null : "c" + id })];
        many.Add(null!);
        using MemoryStream synchronous = new();
        using MemoryStream asynchronous = new();

        Assert.Equal(301, Mapper.WriteAll(many, Json.To(synchronous)));
        Assert.Equal(301, await Mapper.WriteAllAsync(many, Json.To(asynchronous)));

        Assert.Equal(Encoding.UTF8.GetString(synchronous.ToArray()), Encoding.UTF8.GetString(asynchronous.ToArray()));
        Assert.Equal(Mapper.WriteAll(many.ToArray(), Json.ToText()), await Mapper.WriteAllAsync(many.ToArray(), Json.ToText()));
    }

    [Fact]
    public async Task AListOfRowsWrittenAsynchronouslyGivesWhatTheSynchronousCallGives()
    {
        System.Data.DataTable first = new();
        first.Columns.Add("Id", typeof(int));
        first.Rows.Add(1);
        System.Data.DataTable second = new();
        second.Columns.Add("Name", typeof(string));
        second.Rows.Add("b");
        List<System.Data.DataRow> rows = [first.Rows[0], second.Rows[0]];

        Assert.Equal("""[{"Id":1},{"Name":"b"}]""", Mapper.WriteAll(rows, Json.ToText()));
        Assert.Equal("""[{"Id":1},{"Name":"b"}]""", await Mapper.WriteAllAsync(rows, Json.ToText()));
    }

    [Fact]
    public async Task TheTokenStopsAnAsynchronousWriteBetweenItems()
    {
        using MemoryStream stream = new();
        using CancellationTokenSource cancel = new();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Mapper.WriteAllAsync(Async(new[] { One, One }, cancel.Token), Json.To(stream), cancel.Token));
    }

    // ---- what is refused ----------------------------------------------------------------------

    [Fact]
    public void ANullOutputOrANullStreamIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper.Write(One, (Output<string>)null!));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll(new[] { One }, (Output<string>)null!));
        Assert.Throws<ArgumentNullException>(() => Json.To((Stream)null!));
        Assert.Throws<ArgumentNullException>(() => Json.To((IBufferWriter<byte>)null!));
    }

    [Fact]
    public void ADocumentThatIsNotAnArrayIsRefusedWithTheWordsOfTheReads()
    {
        InvalidOperationException fromText = Assert.Throws<InvalidOperationException>(() => Mapper<Order>.MapAll(Json.From("5")));
        InvalidOperationException fromStream = Assert.Throws<InvalidOperationException>(() => Mapper<Order>.Stream(Json.From(Utf8("5"))).ToList());

        Assert.Equal("MapAll and Stream read the elements of a JSON array, and the document holds a JSON number. Use Map for a single value.", fromText.Message);
        Assert.Equal("MapAll and Stream read the elements of a JSON array, and the document starts with a JSON number. Use Map for a single value.", fromStream.Message);
    }

    [Fact]
    public async Task ANullSourceIsRefusedBeforeTheMappingIsLookedAtAndNamesTheArgument()
    {
        Assert.Equal("sources", Assert.Throws<ArgumentNullException>(() => Mapper<Order>.MapAll((List<FlatLine>)null!)).ParamName);
        Assert.Equal("sources", Assert.Throws<ArgumentNullException>(() => Mapper<Dictionary<string, object>>.MapAll((IEnumerable<Order>)null!)).ParamName);
        Assert.Equal("sources", Assert.Throws<ArgumentNullException>(() => Mapper<string>.MapAll((IEnumerable<Order>)null!)).ParamName);
        Assert.Equal("sources", (await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper<Order>.MapAllAsync((DbDataReader)null!))).ParamName);
        Assert.Equal("sources", Assert.Throws<ArgumentNullException>(() => Mapper<Order>.Stream((DbDataReader)null!)).ParamName);
        Assert.Equal("sources", Assert.Throws<ArgumentNullException>(() => Mapper<Order>.StreamAsync((IAsyncEnumerable<FlatLine>)null!)).ParamName);
    }

    [Fact]
    public void ANullSequenceIsRefusedAndOneItemIsNotMany()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll((List<Order>)null!, Json.ToText()));
        Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(One, Json.ToText()));
    }

    [Fact]
    public void AFailureInTheWriteIsTheFailureThatComesOut()
    {
        Assert.Throws<ArgumentException>(() => Mapper.Write(double.NaN, Json.ToText()));

        // The output is usable after a failure.
        Assert.Equal("1", Mapper.Write(1, Json.ToText()));
    }

    private sealed class CountingStream : Stream
    {
        public int Writes { get; private set; }

        public int Largest { get; private set; }

        public int SynchronousWrites { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            SynchronousWrites++;
            Count(count);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Count(count);
            return Task.CompletedTask;
        }

#if !NETFRAMEWORK && !NETSTANDARD2_0
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            SynchronousWrites++;
            Count(buffer.Length);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Count(buffer.Length);
            return ValueTask.CompletedTask;
        }
#endif

        private void Count(int length)
        {
            Writes++;
            Largest = Math.Max(Largest, length);
        }
    }
}
