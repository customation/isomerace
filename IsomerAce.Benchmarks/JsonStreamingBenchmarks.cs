using System.Text.Json;
using BenchmarkDotNet.Attributes;

namespace IsomerAce.Benchmarks;

/// <summary>Whole-result buffering versus bounded output, including when the first bytes arrive.</summary>
[MemoryDiagnoser]
public class JsonStreamingBenchmarks
{
    [Params(100, 10000)]
    public int Count { get; set; }

    public sealed class Row
    {
        public int Id { get; set; }
        public string Text { get; set; } = "";
    }

    private readonly Json.JsonTarget _target = new();
    private readonly Sink _sink = new();
    private Row[] _rows = [];
    private int _read;

    [GlobalSetup]
    public void Setup()
    {
        _rows = [.. Enumerable.Range(0, Count).Select(i => new Row { Id = i, Text = new string('x', 1024) })];
        _sink.ReadCount = () => _read;
        // Compile before measuring output. Both paths must produce the same bytes.
        using MemoryStream expected = new();
        using (Utf8JsonWriter writer = new(expected)) Mapper.WriteAll(_rows, _target.To(writer));
        using MemoryStream actual = new();
        Mapper.WriteAll(_rows, Json.Json.To(actual, _target));
        if (!expected.ToArray().AsSpan().SequenceEqual(actual.ToArray())) throw new InvalidOperationException("JSON differs.");
    }

    private IEnumerable<Row> Rows()
    {
        foreach (Row row in _rows)
        {
            _read++;
            yield return row;
        }
    }

    private void Reset()
    {
        _read = 0;
        _sink.Bytes = 0;
        _sink.LargestWrite = 0;
        _sink.ItemsAtFirstWrite = -1;
    }

    [Benchmark(Baseline = true, Description = "JSON: buffer until the end")]
    public long Buffered()
    {
        Reset();
        using Utf8JsonWriter writer = new(_sink);
        Mapper.WriteAll(Rows(), _target.To(writer));
        writer.Flush();
        return _sink.Bytes;
    }

    [Benchmark(Description = "JSON: bounded stream output")]
    public long Streamed()
    {
        Reset();
        Mapper.WriteAll(Rows(), Json.Json.To(_sink, _target));
        return _sink.Bytes;
    }

    [GlobalCleanup]
    public void ReportDelivery()
        => Console.WriteLine($"Output diagnostic: first write after {_sink.ItemsAtFirstWrite}/{Count} items; largest write {_sink.LargestWrite} bytes; total {_sink.Bytes} bytes.");

    private sealed class Sink : Stream
    {
        public Func<int> ReadCount { get; set; } = null!;
        public long Bytes;
        public int LargestWrite;
        public int ItemsAtFirstWrite;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => Bytes;
        public override long Position { get => Bytes; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (ItemsAtFirstWrite < 0) ItemsAtFirstWrite = ReadCount();
            LargestWrite = Math.Max(LargestWrite, count);
            Bytes += count;
        }
        public override void Write(ReadOnlySpan<byte> buffer) => Write([], 0, buffer.Length);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
