using System.Buffers;
using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>The forms of the JSON target that make a writer of their own: text, bytes, streams, buffer writers and the asynchronous ones.</summary>
public sealed class JsonWritingFormsTests
{
    public sealed class Row
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public decimal Price { get; set; }

        public DateTime Born { get; set; }

        public List<int> Numbers { get; set; } = [];
    }

    private static Row MakeRow(int id) => new()
    {
        Id = id,
        Name = id % 7 == 0 ? null : "Row <" + id + "> with some text to make it longer",
        Price = id / 4m,
        Born = new DateTime(2020, 1, 1).AddMinutes(id),
        Numbers = [id, id + 1, id + 2],
    };

    private static List<Row> Rows(int count) => [.. Enumerable.Range(1, count).Select(MakeRow)];

    private static DataTable Table(int count)
    {
        DataTable table = new("Rows");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));

        for (int id = 1; id <= count; id++)
        {
            table.Rows.Add(id, id % 7 == 0 ? DBNull.Value : "Row <" + id + "> with some text to make it longer", id / 4m);
        }

        return table;
    }

    /// <summary>What a writer of one's own gives: the form every other form must equal.</summary>
    private static string ByWriter(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>A buffer writer that records what it was asked for, and hands out no more than it must.</summary>
    private sealed class Tight : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[1];
        private int _count;

        public int Requests { get; private set; }

        public string Text => Encoding.UTF8.GetString(_buffer, 0, _count);

        public void Advance(int count) => _count += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _buffer.AsMemory(_count);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _buffer.AsSpan(_count);
        }

        private void Grow(int sizeHint)
        {
            Requests++;

            int needed = Math.Max(sizeHint, 1);

            if (_buffer.Length - _count < needed)
            {
                Array.Resize(ref _buffer, _count + needed);
            }
        }
    }

    /// <summary>A stream that records each write and whether it was closed.</summary>
    private sealed class Recording : Stream
    {
        private readonly MemoryStream _inner = new();

        public List<int> Writes { get; } = [];

        public bool Closed { get; private set; }

        public Action<int>? OnWrite { get; set; }

        public string Text => Encoding.UTF8.GetString(_inner.ToArray());

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !Closed;

        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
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
            Writes.Add(count);
            _inner.Write(buffer, offset, count);
            OnWrite?.Invoke(Writes.Count);
        }

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }
    }

    private static async IAsyncEnumerable<T> Sequence<T>(IEnumerable<T> items, Action<int>? each = null)
    {
        int index = 0;

        foreach (T item in items)
        {
            each?.Invoke(++index);
            await Task.Yield();
            yield return item;
        }
    }

    [Fact]
    public void EveryFormWritesWhatTheWriterWrites()
    {
        List<Row> rows = Rows(25);
        string expected = ByWriter(writer => Writing.Default.Write(rows[3], writer));
        string expectedAll = ByWriter(writer => Writing.Default.WriteAll(rows, writer));

        Assert.Equal(expected, Writing.Default.Text(rows[3]));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), Writing.Default.Utf8(rows[3]));
        Assert.Equal(expectedAll, Writing.Default.TextAll(rows));
        Assert.Equal(Encoding.UTF8.GetBytes(expectedAll), Writing.Default.Utf8All(rows));

        using MemoryStream one = new();
        Writing.Default.Write(rows[3], one);
        Assert.Equal(expected, Encoding.UTF8.GetString(one.ToArray()));

        using MemoryStream many = new();
        Writing.Default.WriteAll(rows, many);
        Assert.Equal(expectedAll, Encoding.UTF8.GetString(many.ToArray()));

        Tight buffer = new();
        Writing.Default.Write(rows[3], buffer);
        Assert.Equal(expected, buffer.Text);

        Tight buffers = new();
        Writing.Default.WriteAll(rows, buffers);
        Assert.Equal(expectedAll, buffers.Text);
    }

    [Fact]
    public void TheFormsOfAWebTargetUseItsNames()
    {
        List<Row> rows = Rows(3);

        Assert.StartsWith("[{\"id\":1,\"name\":", Writing.Web.TextAll(rows));
        Assert.Equal(Writing.Web.TextAll(rows), Encoding.UTF8.GetString(Writing.Web.Utf8All(rows)));

        using MemoryStream stream = new();
        Writing.Web.WriteAll(rows, stream);
        Assert.Equal(Writing.Web.TextAll(rows), Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void AStreamIsNotClosedAndWhatIsWrittenFollowsWhatWasThere()
    {
        using Recording stream = new();

        stream.Write([(byte)'>'], 0, 1);
        Writing.Default.Write(MakeRow(1), stream);
        Writing.Default.WriteAll(new[] { 1, 2 }, stream);

        Assert.False(stream.Closed);
        Assert.StartsWith(">{\"Id\":1,", stream.Text);
        Assert.EndsWith("}[1,2]", stream.Text);

        using MemoryStream plain = new();
        plain.Write([(byte)'>'], 0, 1);
        Writing.Default.Write(1, plain);
        Assert.True(plain.CanWrite);
        Assert.Equal(">1", Encoding.UTF8.GetString(plain.ToArray()));
    }

    [Fact]
    public void ABufferWriterIsAskedForRoomAndNothingElseIsDone()
    {
        Tight buffer = new();

        Writing.Default.Write(MakeRow(2), buffer);

        Assert.True(buffer.Requests > 0);
        Assert.Equal(Writing.Default.Text(MakeRow(2)), buffer.Text);
    }

    [Fact]
    public void ABufferOfOnesOwnKeepsWhatWasInItBefore()
    {
        Tight buffer = new();

        Writing.Default.Write(1, buffer);
        Writing.Default.Write(2, buffer);

        Assert.Equal("12", buffer.Text);
    }

    [Fact]
    public void TheShortFormsOfTheStaticClassAreTheDefaultTarget()
    {
        List<Row> rows = Rows(5);

        Assert.Equal(Writing.Default.Text(rows[0]), Json.Text(rows[0]));
        Assert.Equal(Writing.Default.TextAll(rows), Json.TextAll(rows));
        Assert.Equal(Writing.Default.Utf8(rows[0]), Json.Utf8(rows[0]));
        Assert.Equal(Writing.Default.Utf8All(rows), Json.Utf8All(rows));

        using MemoryStream one = new();
        Json.Write(rows[0], one);
        Assert.Equal(Writing.Default.Text(rows[0]), Encoding.UTF8.GetString(one.ToArray()));

        using MemoryStream many = new();
        Json.WriteAll(rows, many);
        Assert.Equal(Writing.Default.TextAll(rows), Encoding.UTF8.GetString(many.ToArray()));
    }

    [Fact]
    public void ARepeatedCallDoesNotChangeAnEarlierResult()
    {
        byte[] first = Writing.Default.Utf8(MakeRow(1));
        string text = Writing.Default.Text(MakeRow(1));

        Writing.Default.Utf8(MakeRow(2));
        Writing.Default.Text(MakeRow(3));

        Assert.Equal(Encoding.UTF8.GetBytes(text), first);
        Assert.Equal(text, Writing.Default.Text(MakeRow(1)));
    }

    [Fact]
    public void AResultLargerThanTheBufferKeptIsRightAndTheNextOneToo()
    {
        List<Row> large = Rows(30_000);
        string expected = JsonSerializer.Serialize(large);

        Assert.True(expected.Length > 2_000_000);
        Assert.Equal(expected, Writing.Default.Text(large));
        Assert.Equal(expected, Writing.Default.TextAll(large));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), Writing.Default.Utf8All(large));
        Assert.Equal("[1]", Writing.Default.Text(new[] { 1 }));
    }

    [Fact]
    public void ManyThreadsWriteAtOnce()
    {
        Parallel.For(0, 200, index =>
        {
            Row row = MakeRow(index + 1);
            string expected = JsonSerializer.Serialize(row);

            for (int turn = 0; turn < 50; turn++)
            {
                Assert.Equal(expected, Writing.Default.Text(row));
                Assert.Equal(expected, Encoding.UTF8.GetString(Writing.Default.Utf8(row)));
            }
        });
    }

    private sealed class Nesting : Writing
    {
        public Nesting()
        {
            Put<Row>(static (writer, name, value) => writer.WriteString(name, Writing.Default.Text(value)));
        }
    }

    [Fact]
    public void APutThatWritesJsonOfItsOwnGetsABufferOfItsOwn()
    {
        Assert.Equal(
            "{\"Row\":" + JsonSerializer.Serialize(JsonSerializer.Serialize(MakeRow(4))) + ",\"After\":1}",
            new Nesting().Text(new { Row = MakeRow(4), After = 1 }));
    }

    [Fact]
    public void ANullArgumentIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => Writing.Default.Write(1, (Stream)null!));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.Write(1, (IBufferWriter<byte>)null!));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.WriteAll(new[] { 1 }, (Stream)null!));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.WriteAll(new[] { 1 }, (IBufferWriter<byte>)null!));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.WriteAll<int[]>(null!, new MemoryStream()));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.WriteAll<int[]>(null!, new Tight()));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.TextAll<int[]>(null!));
        Assert.Throws<ArgumentNullException>(() => Writing.Default.Utf8All<int[]>(null!));
    }

    [Fact]
    public async Task ANullArgumentOfTheAsynchronousFormsIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Writing.Default.WriteAllAsync((DbDataReader)null!, new MemoryStream()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Writing.Default.WriteAllAsync(Table(1).CreateDataReader(), null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Writing.Default.WriteAllAsync((IAsyncEnumerable<int>)null!, new MemoryStream()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Writing.Default.WriteAllAsync(Sequence([1]), null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Json.WriteAllAsync((DbDataReader)null!, new MemoryStream()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Json.WriteAllAsync((IAsyncEnumerable<int>)null!, new MemoryStream()));
    }

    [Fact]
    public async Task AReaderIsWrittenAsAnArrayOfObjects()
    {
        DataTable table = Table(40);
        using Recording stream = new();

        using (DbDataReader reader = table.CreateDataReader())
        {
            await Writing.Default.WriteAllAsync(reader, stream);
        }

        Assert.Equal(Writing.Default.TextAll(table), stream.Text);
        Assert.Equal(JsonSerializer.Serialize(table.Rows.Cast<DataRow>().Select(row => new { Id = (int)row[0], Name = row[1] is string name ? name : null, Price = (decimal)row[2] })), stream.Text);
        Assert.False(stream.Closed);
    }

    [Fact]
    public async Task ALargeResultIsSentInBoundedWrites()
    {
        DataTable table = Table(20_000);
        using Recording stream = new();

        using (DbDataReader reader = table.CreateDataReader())
        {
            await Writing.Default.WriteAllAsync(reader, stream);
        }

        string expected = Writing.Default.TextAll(table);

        Assert.Equal(expected, stream.Text);
        Assert.True(stream.Writes.Count > 20, "writes: " + stream.Writes.Count);
        Assert.All(stream.Writes, size => Assert.InRange(size, 1, 16 * 1024 + 512));
        Assert.Equal(expected.Length, stream.Writes.Sum());
    }

    [Fact]
    public async Task AnAsynchronousSequenceIsSentWhileItIsStillBeingRead()
    {
        int produced = 0;
        int producedAtFirstWrite = -1;
        using Recording stream = new();

        stream.OnWrite = count =>
        {
            if (count == 1)
            {
                producedAtFirstWrite = produced;
            }
        };

        await Writing.Default.WriteAllAsync(Sequence(Rows(5_000), count => produced = count), stream);

        Assert.Equal(Writing.Default.TextAll(Rows(5_000)), stream.Text);
        Assert.InRange(producedAtFirstWrite, 1, 1_000);
        Assert.True(stream.Writes.Count > 10);
        Assert.False(stream.Closed);
    }

    [Fact]
    public async Task AnEmptyReaderIsAnEmptyArray()
    {
        DataTable table = Table(0);
        using MemoryStream stream = new();

        using (DbDataReader reader = table.CreateDataReader())
        {
            await Writing.Default.WriteAllAsync(reader, stream);
        }

        Assert.Equal("[]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AnEmptySequenceIsAnEmptyArrayWhateverItsType()
    {
        using MemoryStream stream = new();

        await Writing.Default.WriteAllAsync(Sequence(Array.Empty<Row>()), stream);
        await Writing.Default.WriteAllAsync(Sequence(Array.Empty<DataRow>()), stream);
        await Writing.Default.WriteAllAsync(Sequence(Array.Empty<int>()), stream);

        Assert.Equal("[][][]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task ASequenceOfAnyItemsIsWrittenAsAnArray()
    {
        List<Row> rows = Rows(30);

        using MemoryStream objects = new();
        await Writing.Default.WriteAllAsync(Sequence(rows), objects);
        Assert.Equal(Writing.Default.TextAll(rows), Encoding.UTF8.GetString(objects.ToArray()));

        using MemoryStream numbers = new();
        await Writing.Default.WriteAllAsync(Sequence(new int?[] { 1, null, 3 }), numbers);
        Assert.Equal("[1,null,3]", Encoding.UTF8.GetString(numbers.ToArray()));

        using MemoryStream rowsOfATable = new();
        DataTable table = Table(5);
        await Writing.Default.WriteAllAsync(Sequence(table.Rows.Cast<DataRow>()), rowsOfATable);
        Assert.Equal(Writing.Default.TextAll(table), Encoding.UTF8.GetString(rowsOfATable.ToArray()));

        using MemoryStream web = new();
        await Writing.Web.WriteAllAsync(Sequence(rows), web);
        Assert.Equal(Writing.Web.TextAll(rows), Encoding.UTF8.GetString(web.ToArray()));

        using MemoryStream viaJson = new();
        await Json.WriteAllAsync(Sequence(rows), viaJson);
        Assert.Equal(Writing.Default.TextAll(rows), Encoding.UTF8.GetString(viaJson.ToArray()));

        using MemoryStream viaJsonReader = new();
        await Json.WriteAllAsync(table.CreateDataReader(), viaJsonReader);
        Assert.Equal(Writing.Default.TextAll(table), Encoding.UTF8.GetString(viaJsonReader.ToArray()));
    }

    [Fact]
    public async Task ACancelledTokenStopsTheWriting()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        using MemoryStream stream = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Writing.Default.WriteAllAsync(Table(10).CreateDataReader(), stream, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Writing.Default.WriteAllAsync(Sequence(Rows(10)), stream, cancelled.Token));
        Assert.True(stream.CanWrite);
    }

    [Fact]
    public async Task CancellationBetweenItemsStopsTheWritingAndLeavesTheStreamOpen()
    {
        using CancellationTokenSource source = new();
        int taken = 0;
        using Recording stream = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Writing.Default.WriteAllAsync(
            Sequence(Rows(100), count =>
            {
                taken = count;

                if (count == 5)
                {
                    source.Cancel();
                }
            }),
            stream,
            source.Token));

        Assert.True(taken < 100);
        Assert.False(stream.Closed);
    }

    [Fact]
    public async Task AFailingValueSurfacesAndLeavesTheStreamOpen()
    {
        using Recording stream = new();

        await Assert.ThrowsAsync<ArgumentException>(() => Writing.Default.WriteAllAsync(Sequence(new[] { 1.5, double.NaN }), stream));
        Assert.False(stream.Closed);
    }
}
