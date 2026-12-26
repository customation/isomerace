using System.Buffers;
using System.Data;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>What the library's JSON target does when a write fails, with a sequence of mixed classes, and with a key that is not valid text.</summary>
public sealed class JsonWritingFailureTests
{
    public sealed class Pt
    {
        public int X { get; set; }

        public string? Label { get; set; }
    }

    public sealed class Bad
    {
        public int A { get; set; }

        public double B { get; set; }
    }

    /// <summary>A stream that was working and is gone: every write and flush fails.</summary>
    private sealed class DeadStream : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new IOException("gone");

        public override Task FlushAsync(CancellationToken cancellationToken) => throw new IOException("gone");

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("gone");

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new IOException("gone");

#if NET
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("gone");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("gone");
#endif
    }

    /// <summary>A buffer writer that only counts what it was given.</summary>
    private sealed class Sink : IBufferWriter<byte>
    {
        private byte[] _buffer = new byte[256];

        public int Count { get; private set; }

        public void Advance(int count) => Count += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _buffer.AsMemory(Count);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _buffer.AsSpan(Count);
        }

        private void Grow(int sizeHint)
        {
            if (_buffer.Length - Count < Math.Max(sizeHint, 1))
            {
                Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, Count + Math.Max(sizeHint, 1)));
            }
        }
    }

    private static async IAsyncEnumerable<T> Items<T>(IEnumerable<T> items, Exception? failure = null, Action<int>? each = null)
    {
        int index = 0;

        foreach (T item in items)
        {
            await Task.Yield();
            each?.Invoke(index++);
            yield return item;
        }

        if (failure != null)
        {
            throw failure;
        }
    }

    private static IEnumerable<int> ThenFails()
    {
        yield return 1;
        yield return 2;
        throw new InvalidOperationException("source broke");
    }

    [Fact]
    public async Task TheFailureOfASequenceIsTheOneThatIsThrownWhereTheStreamIsGone()
    {
        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Mapper.WriteAllAsync(Items([1, 2], new InvalidOperationException("source broke")), Json.To(new DeadStream())));

        Assert.Equal("source broke", failure.Message);
    }

    [Fact]
    public async Task ACancellationIsTheOneThatIsThrownWhereTheStreamIsGone()
    {
        using CancellationTokenSource cancellation = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Mapper.WriteAllAsync(Items(Enumerable.Range(0, 100), each: index => { if (index == 3) { cancellation.Cancel(); } }), Json.To(new DeadStream()), cancellation.Token));

        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);
        using DataTableReader reader = table.CreateDataReader();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(reader, Json.To(new DeadStream()), cancellation.Token));
    }

    [Fact]
    public async Task ARowThatCannotBeWrittenIsTheFailureThatIsThrownWhereTheStreamIsGone()
    {
        using DataTable table = new();
        table.Columns.Add("Id", typeof(double));
        table.Rows.Add(1.0);
        table.Rows.Add(double.NaN);
        using DataTableReader reader = table.CreateDataReader();

        await Assert.ThrowsAsync<DataException>(() => Mapper.WriteAllAsync(reader, Json.To(new DeadStream())));
    }

    /// <summary>A stream that is only awaited, as that of a response is.</summary>
    private sealed class AwaitedStream : MemoryStream
    {
        public int Synchronous { get; private set; }

        public override void Flush() => Synchronous++;

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    [Fact]
    public async Task AnAwaitedWriteThatFailsDoesNotFlushTheStreamWithoutAwaiting()
    {
        using AwaitedStream stream = new();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Mapper.WriteAllAsync(Items([1, 2], new InvalidOperationException("source broke")), Json.To(stream)));

        Assert.Equal(0, stream.Synchronous);
    }

    [Fact]
    public async Task ACancelledWriteSendsNothingMoreToTheStream()
    {
        using MemoryStream stream = new();
        using CancellationTokenSource cancellation = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Mapper.WriteAllAsync(Items(Enumerable.Range(0, 1000), each: index => { if (index == 40) { cancellation.Cancel(); } }), Json.To(stream), cancellation.Token));

        // About 16 KB are held back before they are sent; far less than that had been written.
        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public async Task WhatWasSentBeforeAFailureStaysInTheStream()
    {
        using MemoryStream stream = new();
        Pt[] many = [.. Enumerable.Range(0, 3000).Select(index => new Pt { X = index, Label = new string('x', 20) })];

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Mapper.WriteAllAsync(Items(many, new InvalidOperationException("source broke")), Json.To(stream)));

        string sent = Encoding.UTF8.GetString(stream.ToArray());

        Assert.StartsWith("""[{"X":0,"Label":"xxxxxxxxxxxxxxxxxxxx"},""", sent);
        Assert.True(stream.Length >= 16 * 1024);
        Assert.True(stream.Length < 3000 * 40);
    }

    [Fact]
    public void TheFailureOfASequenceIsTheOneThatIsThrownWhereTheStreamIsGoneForTheSynchronousFormsToo()
    {
        Assert.Equal("source broke", Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(ThenFails(), Json.To(new DeadStream()))).Message);
        Assert.Equal("source broke", Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(ThenFails(), Json.To(new DeadStream(), Writing.Default))).Message);
        Assert.Throws<ArgumentException>(() => Mapper.Write(double.NaN, Json.To(new DeadStream())));
        Assert.Throws<ArgumentException>(() => Mapper.Write(new Bad { A = 1, B = double.NaN }, Json.To(new DeadStream())));
    }

    [Fact]
    public void AWriteThatFailsLeavesNothingOfTheItemInTheStreamOrTheBuffer()
    {
        using MemoryStream stream = new();

        Assert.Throws<ArgumentException>(() => Mapper.Write(new Bad { A = 1, B = double.NaN }, Json.To(stream)));
        Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(ThenFails(), Json.To(stream)));
        Assert.Equal(0, stream.Length);

        Sink buffer = new();

        Assert.Throws<ArgumentException>(() => Mapper.Write(new Bad { B = double.NaN }, Json.To(buffer, Writing.Default)));
        Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(ThenFails(), Json.To(buffer, Writing.Default)));
        Assert.Equal(0, buffer.Count);

        // A target that failed writes the next item as it always did.
        Assert.Equal("""{"A":2,"B":1.5}""", Mapper.Write(new Bad { A = 2, B = 1.5 }, Json.ToText(Writing.Default)));
        Mapper.Write(new Bad { A = 3, B = 2 }, Json.To(stream));
        Assert.Equal("""{"A":3,"B":2}""", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task ASequenceOfDifferentClassesIsWrittenAsTheSynchronousFormsWriteIt()
    {
        object[] mixed = [new Pt { X = 1 }, 5, "s", new Bad { A = 2, B = 0.5 }, null!, new Pt { X = 3, Label = "q" }];
        using MemoryStream stream = new();

        await Mapper.WriteAllAsync(Items(mixed), Json.To(stream));

        Assert.Equal("""[{"X":1,"Label":null},5,"s",{"A":2,"B":0.5},null,{"X":3,"Label":"q"}]""", Encoding.UTF8.GetString(stream.ToArray()));
        Assert.Equal(Mapper.WriteAll(mixed, Json.ToText()), Encoding.UTF8.GetString(stream.ToArray()));

        // The order does not matter: the first item does not decide.
        using MemoryStream reversed = new();

        await Mapper.WriteAllAsync(Items(Enumerable.Reverse(mixed)), Json.To(reversed));

        Assert.Equal(Mapper.WriteAll(Enumerable.Reverse(mixed).ToArray(), Json.ToText()), Encoding.UTF8.GetString(reversed.ToArray()));
    }

    [Fact]
    public async Task ASequenceOfOneClassIsStillLookedUpOnce()
    {
        using MemoryStream stream = new();

        await Mapper.WriteAllAsync(Items([new Pt { X = 1 }, new Pt { X = 2 }]), Json.To(stream));

        Assert.Equal("""[{"X":1,"Label":null},{"X":2,"Label":null}]""", Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>The keys are given as the numbers of their UTF-16 units: a test runner takes one half of a pair for another.</summary>
    [Theory]
    [InlineData("0061 D800 0062")]
    [InlineData("0061 DC00 0062")]
    [InlineData("D800")]
    [InlineData("DC00 D800")]
    [InlineData("0061 D83D DE00 0062")]
    [InlineData("D83D D83D DE00")]
    [InlineData("DE00 D83D DE00 D83D")]
    [InlineData("0070 006C 0061 0069 006E")]
    public void ADictionaryKeyThatIsNotValidTextIsWrittenAsTheSerializerWritesIt(string units)
    {
        string key = new([.. units.Split(' ').Select(unit => (char)Convert.ToInt32(unit, 16))]);
        Dictionary<string, int> dictionary = new() { [key] = 1 };

        Assert.Equal(JsonSerializer.Serialize(dictionary), Mapper.Write(dictionary, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(dictionary), Encoding.UTF8.GetString(Mapper.Write(dictionary, Json.ToUtf8(Writing.Default))));
        Assert.Equal(
            JsonSerializer.Serialize(dictionary, new JsonSerializerOptions(JsonSerializerDefaults.Web) { DictionaryKeyPolicy = JsonNamingPolicy.CamelCase }),
            Mapper.Write(dictionary, Json.ToText(Writing.Web)));
    }
}
