using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>Models and helpers shared by the tests of the front: inputs, outputs and what they give <c>Mapper</c>.</summary>
internal static class FrontKit
{
    public sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    /// <summary>One line of an order on each object: what a join gives, as objects.</summary>
    public sealed class FlatLine
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public int LinesId { get; set; }

        public string? LinesProduct { get; set; }
    }

    /// <summary>The same rows as text: two orders, the first with two lines.</summary>
    public const string OrdersCsv = "Id,Customer,LinesId,LinesProduct\n1,Ada,10,Anvil\n1,Ada,11,Rope\n2,Bob,12,Saw\n";

    public static FlatLine[] FlatLines() =>
    [
        new() { Id = 1, Customer = "Ada", LinesId = 10, LinesProduct = "Anvil" },
        new() { Id = 1, Customer = "Ada", LinesId = 11, LinesProduct = "Rope" },
        new() { Id = 2, Customer = "Bob", LinesId = 12, LinesProduct = "Saw" },
    ];

    public static Dictionary<string, object?>[] FlatDictionaries() =>
    [
        new() { ["Id"] = 1, ["Customer"] = "Ada", ["LinesId"] = 10, ["LinesProduct"] = "Anvil" },
        new() { ["Id"] = 1, ["Customer"] = "Ada", ["LinesId"] = 11, ["LinesProduct"] = "Rope" },
        new() { ["Id"] = 2, ["Customer"] = "Bob", ["LinesId"] = 12, ["LinesProduct"] = "Saw" },
    ];

    /// <summary>The two orders of <see cref="OrdersCsv"/>, folded.</summary>
    public static void AssertFolded(IReadOnlyList<Order> orders)
    {
        Assert.Equal(2, orders.Count);
        Assert.Equal((1, "Ada"), (orders[0].Id, orders[0].Customer));
        Assert.Equal(["Anvil", "Rope"], orders[0].Lines.Select(line => line.Product));
        Assert.Equal((2, "Bob"), (orders[1].Id, orders[1].Customer));
        Assert.Equal(["Saw"], orders[1].Lines.Select(line => line.Product));
    }

    public static MemoryStream Utf8(string text) => new(new UTF8Encoding(false).GetBytes(text));

    /// <summary>A file with the text, which the caller deletes.</summary>
    public static string TempFile(string text, string extension = ".csv")
    {
        string path = Path.Combine(Path.GetTempPath(), "isomerace-front-" + Guid.NewGuid().ToString("N") + extension);
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
        return path;
    }

    /// <summary>True when nothing has the file open: a handle that does not share would be refused.</summary>
    public static bool IsClosed(string path)
    {
        try
        {
            using FileStream exclusive = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static async IAsyncEnumerable<T> Async<T>(IEnumerable<T> items, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (T item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return item;
        }
    }

    public static async Task<List<T>> Collect<T>(IAsyncEnumerable<T> items)
    {
        List<T> all = [];

        await foreach (T item in items)
        {
            all.Add(item);
        }

        return all;
    }

    /// <summary>A buffer writer that keeps what it was given, as UTF-8 text.</summary>
    public sealed class ByteBuffer : IBufferWriter<byte>
    {
        private byte[] _bytes = new byte[64];
        private int _length;

        public string Text => Encoding.UTF8.GetString(_bytes, 0, _length);

        public void Advance(int count) => _length += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _bytes.AsMemory(_length);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Grow(sizeHint);
            return _bytes.AsSpan(_length);
        }

        private void Grow(int sizeHint)
        {
            int needed = _length + Math.Max(sizeHint, 1);

            if (needed > _bytes.Length)
            {
                Array.Resize(ref _bytes, Math.Max(needed, _bytes.Length * 2));
            }
        }
    }

    /// <summary>A stream that cannot seek, and says whether it was disposed and how often it was read without waiting.</summary>
    public sealed class WatchedStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes);

        public bool Disposed { get; private set; }

        public int SynchronousReads { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            SynchronousReads++;
            return _inner.Read(buffer, offset, count);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.ReadAsync(buffer, offset, count, cancellationToken);

#if !NETFRAMEWORK && !NETSTANDARD2_0
        public override int Read(Span<byte> buffer)
        {
            SynchronousReads++;
            return _inner.Read(buffer);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer, cancellationToken);
#endif

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
