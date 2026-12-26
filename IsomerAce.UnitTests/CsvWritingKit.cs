using System.Buffers;
using System.Text;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>What the tests of the CSV writer share: places to write to that behave as the tests need.</summary>
internal static class CsvWritingKit
{
    public static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>A second copy of the library, loaded from its bytes: what is registered in it is seen by no other test.</summary>
    public static System.Reflection.Assembly AnotherLibrary()
    {
        byte[] bytes = File.ReadAllBytes(typeof(Csv).Assembly.Location);
#if NET
        return new System.Runtime.Loader.AssemblyLoadContext("library-for-csv").LoadFromStream(new MemoryStream(bytes));
#else
        return System.Reflection.Assembly.Load(bytes);
#endif
    }

    /// <summary>A path in a folder of the test run's own, where no file is.</summary>
    public static string NewPath() => Path.Combine(Path.GetTempPath(), $"isomerace-{Guid.NewGuid():N}.csv");

    /// <summary>What each of the five outputs writes of <paramref name="items"/>, as bytes in the encoding of the options.</summary>
    public static IEnumerable<(string Name, byte[] Bytes)> EveryOutput<TItems>(TItems items, long rows, CsvOptions options)
    {
        bool utf8 = options.Encoding is null || options.Encoding.CodePage == Encoding.UTF8.CodePage;
        string text = Mapper.WriteAll(items, Csv.ToText(options));
        yield return ("ToText", [.. options.Encoding?.GetPreamble() ?? [], .. (options.Encoding ?? Utf8).GetBytes(text)]);

        if (utf8)
        {
            yield return ("ToUtf8", Mapper.WriteAll(items, Csv.ToUtf8(options)));

            BufferWriter buffer = new();
            Assert.Equal(rows, Mapper.WriteAll(items, Csv.To(buffer, options)));
            yield return ("To(buffer)", buffer.ToArray());
        }

        using ForwardStream stream = new();
        Assert.Equal(rows, Mapper.WriteAll(items, Csv.To(stream, options)));
        yield return ("To(stream)", stream.ToArray());

        string path = NewPath();
        try
        {
            Assert.Equal(rows, Mapper.WriteAll(items, Csv.ToFile(path, options)));
            yield return ("ToFile", File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    public static async IAsyncEnumerable<T> Async<T>(IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

    /// <summary>A buffer writer that hands out no more room than it is asked for.</summary>
    public sealed class BufferWriter : IBufferWriter<byte>
    {
        private readonly List<byte> _bytes = [];
        private byte[] _room = [];

        public byte[] ToArray() => [.. _bytes];

        public void Advance(int count) => _bytes.AddRange(_room.Take(count));

        public Memory<byte> GetMemory(int sizeHint = 0) => _room = new byte[Math.Max(sizeHint, 7)];

        public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;
    }

    /// <summary>A stream that can only be written, and says when it is flushed and closed.</summary>
    public class ForwardStream : Stream
    {
        private readonly MemoryStream _held = new();

        public int Writes { get; protected set; }

        public int LargestWrite { get; private set; }

        public int Flushes { get; protected set; }

        public bool Closed { get; private set; }

        public byte[] ToArray() => _held.ToArray();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        protected void Keep(byte[] buffer, int offset, int count)
        {
            Writes++;
            LargestWrite = Math.Max(LargestWrite, count);
            _held.Write(buffer, offset, count);
        }

        public override void Write(byte[] buffer, int offset, int count) => Keep(buffer, offset, count);

        public override void Flush() => Flushes++;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) => Closed = true;
    }

    /// <summary>A stream such as a web server's response body: every synchronous write and flush is an error.</summary>
    public sealed class AwaitedStream : ForwardStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override void WriteByte(byte value) => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override void Flush() => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            Keep(buffer, offset, count);
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushes++;
            return Task.CompletedTask;
        }
    }
}
