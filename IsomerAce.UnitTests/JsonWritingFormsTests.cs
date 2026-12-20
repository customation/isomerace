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
        string expected = ByWriter(writer => Mapper.Write(rows[3], Writing.Default.To(writer)));
        string expectedAll = ByWriter(writer => Mapper.WriteAll(rows, Writing.Default.To(writer)));

        Assert.Equal(expected, Mapper.Write(rows[3], Json.ToText(Writing.Default)));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), Mapper.Write(rows[3], Json.ToUtf8(Writing.Default)));
        Assert.Equal(expectedAll, Mapper.WriteAll(rows, Json.ToText(Writing.Default)));
        Assert.Equal(Encoding.UTF8.GetBytes(expectedAll), Mapper.WriteAll(rows, Json.ToUtf8(Writing.Default)));

        using MemoryStream one = new();
        Mapper.Write(rows[3], Json.To(one, Writing.Default));
        Assert.Equal(expected, Encoding.UTF8.GetString(one.ToArray()));

        using MemoryStream many = new();
        Mapper.WriteAll(rows, Json.To(many, Writing.Default));
        Assert.Equal(expectedAll, Encoding.UTF8.GetString(many.ToArray()));

        Tight buffer = new();
        Mapper.Write(rows[3], Json.To(buffer, Writing.Default));
        Assert.Equal(expected, buffer.Text);

        Tight buffers = new();
        Mapper.WriteAll(rows, Json.To(buffers, Writing.Default));
        Assert.Equal(expectedAll, buffers.Text);
    }

    [Fact]
    public void TheFormsOfAWebTargetUseItsNames()
    {
        List<Row> rows = Rows(3);

        Assert.StartsWith("[{\"id\":1,\"name\":", Mapper.WriteAll(rows, Json.ToText(Writing.Web)));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Web)), Encoding.UTF8.GetString(Mapper.WriteAll(rows, Json.ToUtf8(Writing.Web))));

        using MemoryStream stream = new();
        Mapper.WriteAll(rows, Json.To(stream, Writing.Web));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Web)), Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void AStreamIsNotClosedAndWhatIsWrittenFollowsWhatWasThere()
    {
        using Recording stream = new();

        stream.Write([(byte)'>'], 0, 1);
        Mapper.Write(MakeRow(1), Json.To(stream, Writing.Default));
        Mapper.WriteAll(new[] { 1, 2 }, Json.To(stream, Writing.Default));

        Assert.False(stream.Closed);
        Assert.StartsWith(">{\"Id\":1,", stream.Text);
        Assert.EndsWith("}[1,2]", stream.Text);

        using MemoryStream plain = new();
        plain.Write([(byte)'>'], 0, 1);
        Mapper.Write(1, Json.To(plain, Writing.Default));
        Assert.True(plain.CanWrite);
        Assert.Equal(">1", Encoding.UTF8.GetString(plain.ToArray()));
    }

    [Fact]
    public void ABufferWriterIsAskedForRoomAndNothingElseIsDone()
    {
        Tight buffer = new();

        Mapper.Write(MakeRow(2), Json.To(buffer, Writing.Default));

        Assert.True(buffer.Requests > 0);
        Assert.Equal(Mapper.Write(MakeRow(2), Json.ToText(Writing.Default)), buffer.Text);
    }

    [Fact]
    public void ABufferOfOnesOwnKeepsWhatWasInItBefore()
    {
        Tight buffer = new();

        Mapper.Write(1, Json.To(buffer, Writing.Default));
        Mapper.Write(2, Json.To(buffer, Writing.Default));

        Assert.Equal("12", buffer.Text);
    }

    [Fact]
    public void TheShortFormsOfTheStaticClassAreTheDefaultTarget()
    {
        List<Row> rows = Rows(5);

        Assert.Equal(Mapper.Write(rows[0], Json.ToText(Writing.Default)), Mapper.Write(rows[0], Json.ToText()));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Default)), Mapper.WriteAll(rows, Json.ToText()));
        Assert.Equal(Mapper.Write(rows[0], Json.ToUtf8(Writing.Default)), Mapper.Write(rows[0], Json.ToUtf8()));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToUtf8(Writing.Default)), Mapper.WriteAll(rows, Json.ToUtf8()));

        using MemoryStream one = new();
        Mapper.Write(rows[0], Json.To(one));
        Assert.Equal(Mapper.Write(rows[0], Json.ToText(Writing.Default)), Encoding.UTF8.GetString(one.ToArray()));

        using MemoryStream many = new();
        Mapper.WriteAll(rows, Json.To(many));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Default)), Encoding.UTF8.GetString(many.ToArray()));
    }

    [Fact]
    public void ARepeatedCallDoesNotChangeAnEarlierResult()
    {
        byte[] first = Mapper.Write(MakeRow(1), Json.ToUtf8(Writing.Default));
        string text = Mapper.Write(MakeRow(1), Json.ToText(Writing.Default));

        Mapper.Write(MakeRow(2), Json.ToUtf8(Writing.Default));
        Mapper.Write(MakeRow(3), Json.ToText(Writing.Default));

        Assert.Equal(Encoding.UTF8.GetBytes(text), first);
        Assert.Equal(text, Mapper.Write(MakeRow(1), Json.ToText(Writing.Default)));
    }

    [Fact]
    public void AResultLargerThanTheBufferKeptIsRightAndTheNextOneToo()
    {
        List<Row> large = Rows(30_000);
        string expected = JsonSerializer.Serialize(large);

        Assert.True(expected.Length > 2_000_000);
        Assert.Equal(expected, Mapper.Write(large, Json.ToText(Writing.Default)));
        Assert.Equal(expected, Mapper.WriteAll(large, Json.ToText(Writing.Default)));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), Mapper.WriteAll(large, Json.ToUtf8(Writing.Default)));
        Assert.Equal("[1]", Mapper.Write(new[] { 1 }, Json.ToText(Writing.Default)));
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
                Assert.Equal(expected, Mapper.Write(row, Json.ToText(Writing.Default)));
                Assert.Equal(expected, Encoding.UTF8.GetString(Mapper.Write(row, Json.ToUtf8(Writing.Default))));
            }
        });
    }

    private sealed class Nesting : Writing
    {
        public Nesting()
        {
            Put<Row>(static (writer, name, value) => writer.WriteString(name, Mapper.Write(value, Json.ToText(Writing.Default))));
        }
    }

    [Fact]
    public void APutThatWritesJsonOfItsOwnGetsABufferOfItsOwn()
    {
        Assert.Equal(
            "{\"Row\":" + JsonSerializer.Serialize(JsonSerializer.Serialize(MakeRow(4))) + ",\"After\":1}",
            Mapper.Write(new { Row = MakeRow(4), After = 1 }, Json.ToText(new Nesting())));
    }

    [Fact]
    public void ANullArgumentIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper.Write(1, Json.To((Stream)null!, Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.Write(1, Json.To((IBufferWriter<byte>)null!, Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll(new[] { 1 }, Json.To((Stream)null!, Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll(new[] { 1 }, Json.To((IBufferWriter<byte>)null!, Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll((object)null!, Json.To(new MemoryStream(), Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll((object)null!, Json.To(new Tight(), Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll((object)null!, Json.ToText(Writing.Default)));
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll((object)null!, Json.ToUtf8(Writing.Default)));
    }

    [Fact]
    public async Task ANullArgumentOfTheAsynchronousFormsIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper.WriteAllAsync((DbDataReader)null!, Json.To(new MemoryStream(), Writing.Default)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper.WriteAllAsync(Table(1).CreateDataReader(), Json.To((Stream)null!, Writing.Default)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper.WriteAllAsync((IAsyncEnumerable<int>)null!, Json.To(new MemoryStream(), Writing.Default)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper.WriteAllAsync(Sequence([1]), Json.To((Stream)null!, Writing.Default)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper.WriteAllAsync((DbDataReader)null!, Json.To(new MemoryStream())));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Mapper.WriteAllAsync((IAsyncEnumerable<int>)null!, Json.To(new MemoryStream())));
    }

    [Fact]
    public async Task AReaderIsWrittenAsAnArrayOfObjects()
    {
        DataTable table = Table(40);
        using Recording stream = new();

        using (DbDataReader reader = table.CreateDataReader())
        {
            await Mapper.WriteAllAsync(reader, Json.To(stream, Writing.Default));
        }

        Assert.Equal(Mapper.WriteAll(table, Json.ToText(Writing.Default)), stream.Text);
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
            await Mapper.WriteAllAsync(reader, Json.To(stream, Writing.Default));
        }

        string expected = Mapper.WriteAll(table, Json.ToText(Writing.Default));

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

        await Mapper.WriteAllAsync(Sequence(Rows(5_000), count => produced = count), Json.To(stream, Writing.Default));

        Assert.Equal(Mapper.WriteAll(Rows(5_000), Json.ToText(Writing.Default)), stream.Text);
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
            await Mapper.WriteAllAsync(reader, Json.To(stream, Writing.Default));
        }

        Assert.Equal("[]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AnEmptySequenceIsAnEmptyArrayWhateverItsType()
    {
        using MemoryStream stream = new();

        await Mapper.WriteAllAsync(Sequence(Array.Empty<Row>()), Json.To(stream, Writing.Default));
        await Mapper.WriteAllAsync(Sequence(Array.Empty<DataRow>()), Json.To(stream, Writing.Default));
        await Mapper.WriteAllAsync(Sequence(Array.Empty<int>()), Json.To(stream, Writing.Default));

        Assert.Equal("[][][]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task ASequenceOfAnyItemsIsWrittenAsAnArray()
    {
        List<Row> rows = Rows(30);

        using MemoryStream objects = new();
        await Mapper.WriteAllAsync(Sequence(rows), Json.To(objects, Writing.Default));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Default)), Encoding.UTF8.GetString(objects.ToArray()));

        using MemoryStream numbers = new();
        await Mapper.WriteAllAsync(Sequence(new int?[] { 1, null, 3 }), Json.To(numbers, Writing.Default));
        Assert.Equal("[1,null,3]", Encoding.UTF8.GetString(numbers.ToArray()));

        using MemoryStream rowsOfATable = new();
        DataTable table = Table(5);
        await Mapper.WriteAllAsync(Sequence(table.Rows.Cast<DataRow>()), Json.To(rowsOfATable, Writing.Default));
        Assert.Equal(Mapper.WriteAll(table, Json.ToText(Writing.Default)), Encoding.UTF8.GetString(rowsOfATable.ToArray()));

        using MemoryStream web = new();
        await Mapper.WriteAllAsync(Sequence(rows), Json.To(web, Writing.Web));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Web)), Encoding.UTF8.GetString(web.ToArray()));

        using MemoryStream viaJson = new();
        await Mapper.WriteAllAsync(Sequence(rows), Json.To(viaJson));
        Assert.Equal(Mapper.WriteAll(rows, Json.ToText(Writing.Default)), Encoding.UTF8.GetString(viaJson.ToArray()));

        using MemoryStream viaJsonReader = new();
        await Mapper.WriteAllAsync(table.CreateDataReader(), Json.To(viaJsonReader));
        Assert.Equal(Mapper.WriteAll(table, Json.ToText(Writing.Default)), Encoding.UTF8.GetString(viaJsonReader.ToArray()));
    }

    [Fact]
    public async Task ACancelledTokenStopsTheWriting()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        using MemoryStream stream = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(Table(10).CreateDataReader(), Json.To(stream, Writing.Default), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(Sequence(Rows(10)), Json.To(stream, Writing.Default), cancelled.Token));
        Assert.True(stream.CanWrite);
    }

    [Fact]
    public async Task CancellationBetweenItemsStopsTheWritingAndLeavesTheStreamOpen()
    {
        using CancellationTokenSource source = new();
        int taken = 0;
        using Recording stream = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(Sequence(Rows(100), count =>
            {
                taken = count;

                if (count == 5)
                {
                    source.Cancel();
                }
            }), Json.To(stream, Writing.Default), source.Token));

        Assert.True(taken < 100);
        Assert.False(stream.Closed);
    }

    [Fact]
    public async Task AFailingValueSurfacesAndLeavesTheStreamOpen()
    {
        using Recording stream = new();

        await Assert.ThrowsAsync<ArgumentException>(() => Mapper.WriteAllAsync(Sequence(new[] { 1.5, double.NaN }), Json.To(stream, Writing.Default)));
        Assert.False(stream.Closed);
    }
}
