using System.Data;
using System.Text;
using Writing = IsomerAce.Json.JsonTarget;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;

public sealed class JsonStreamingTests
{
    public sealed class Item
    {
        public int Id { get; set; }
        public string? Text { get; set; }
    }

    private sealed class Output : MemoryStream
    {
        public int LargestWrite { get; private set; }
        public int Writes { get; private set; }
        public Action? OnWrite { get; set; }
        public Exception? Failure { get; set; }

        public override void Write(byte[] buffer, int offset, int count)
        {
            Writes++;
            if (Failure != null)
            {
                throw Failure;
            }

            LargestWrite = Math.Max(LargestWrite, count);
            base.Write(buffer, offset, count);
            OnWrite?.Invoke();
        }

        public string Text => Encoding.UTF8.GetString(ToArray());
    }

    [Fact]
    public void ObjectsReachTheStreamBeforeEnumerationFinishes()
    {
        using Output output = new();
        string text = new('x', 1024);
        bool disposed = false;
        IEnumerable<Item> Items()
        {
            try
            {
                for (int i = 0; i < 256; i++)
                {
                    if (i == 128)
                    {
                        Assert.True(output.Length > 0);
                    }

                    yield return new Item { Id = i, Text = text };
                }
            }
            finally
            {
                disposed = true;
            }
        }

        Json.WriteAll(Items(), output);
        Assert.True(disposed);
        Assert.True(output.CanWrite);
        Assert.InRange(output.LargestWrite, 1, 64 * 1024);
        Assert.Equal(Json.TextAll(Enumerable.Range(0, 256).Select(i => new Item { Id = i, Text = text })), output.Text);
    }

    [Fact]
    public void PrimitiveElementsAlsoStreamInChunks()
    {
        using Output output = new();
        IEnumerable<int> Items()
        {
            for (int i = 0; i < 20000; i++)
            {
                if (i == 15000)
                {
                    Assert.True(output.Length > 0);
                }

                yield return i;
            }
        }

        Json.WriteAll(Items(), output);
        Assert.Equal(Json.TextAll(Enumerable.Range(0, 20000)), output.Text);
        Assert.InRange(output.LargestWrite, 1, 64 * 1024);
    }

    [Fact]
    public void ReaderRowsReachTheStreamBeforeTheReaderEnds()
    {
        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Text", typeof(string));
        for (int i = 0; i < 256; i++)
        {
            table.Rows.Add(i, new string('x', 1024));
        }

        using var reader = table.CreateDataReader();
        using Output output = new();
        bool sentEarly = false;
        output.OnWrite = () =>
        {
            if (output.Writes == 1)
            {
                sentEarly = reader.GetInt32(0) < 255;
            }
        };
        Json.WriteAll(reader, output);
        Assert.True(sentEarly);
        Assert.False(reader.IsClosed);
        Assert.Equal(Json.TextAll(table), output.Text);
    }

    [Fact]
    public void LargeTokensNestedCollectionsAndCustomPutsKeepTheirContents()
    {
        using Output output = new();
        string text = new string('x', 100000) + "é😀\"\\\n";
        StreamingTarget target = new();
        Item[] items = [new() { Id = 7, Text = text }, new() { Id = 8 }];
        target.WriteAll(new[] { items, items }, output);
        Assert.Equal(target.TextAll(new[] { items, items }), output.Text);
        Assert.True(output.CanWrite);
    }

    private sealed class StreamingTarget : Writing
    {
        public StreamingTarget() => Put<int>(static (writer, name, value) => writer.WriteNumber(name, value + 1));
    }

    [Fact]
    public void ASourceFailureAfterSomeOutputIsNotReplacedOrFlushedOnDispose()
    {
        using Output output = new();
        InvalidOperationException failure = new("source broke");
        int writesAtFailure = 0;
        IEnumerable<string> Items()
        {
            for (int i = 0; i < 100; i++)
            {
                yield return new string('x', 1024);
            }

            Assert.True(output.Length > 0);
            writesAtFailure = output.Writes;
            throw failure;
        }

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => Json.WriteAll(Items(), output)));
        Assert.Equal(writesAtFailure, output.Writes);
        Assert.True(output.CanWrite);
    }

    [Fact]
    public void AStreamFailureStopsTheSourceAndIsNotRetriedByCleanup()
    {
        IOException failure = new("stream broke");
        using Output output = new() { Failure = failure };
        int read = 0;
        bool disposed = false;
        IEnumerable<string> Items()
        {
            try
            {
                while (read++ < 1000)
                {
                    yield return new string('x', 1024);
                }
            }
            finally
            {
                disposed = true;
            }
        }

        Assert.Same(failure, Assert.Throws<IOException>(() => Json.WriteAll(Items(), output)));
        Assert.True(disposed);
        Assert.InRange(read, 1, 999);
        Assert.Equal(1, output.Writes);
    }

    [Fact]
    public void AStreamFailureWhileWritingColumnsKeepsTheOriginalException()
    {
        using DataTable table = new();
        table.Columns.Add("Text", typeof(string));
        for (int i = 0; i < 100; i++) table.Rows.Add(new string('x', 1024));
        IOException failure = new("stream broke");
        using Output output = new() { Failure = failure };
        Assert.Same(failure, Assert.Throws<IOException>(() => Json.WriteAll(table, output)));
        Assert.Equal(1, output.Writes);
    }
}
