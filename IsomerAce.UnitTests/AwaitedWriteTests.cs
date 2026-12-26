using System.Collections;
using System.Data;
using System.Data.Common;
using IsomerAce.Data;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

/// <summary>
/// What an awaited write holds of the items it has read: no more than a stretch of the output's own, whatever the
/// source is and however many items it has.
/// </summary>
public sealed class AwaitedWriteTests
{
    /// <summary>Some 4 MB as JSON.</summary>
    private const int Many = 200_000;

    /// <summary>For the sources that are written as one of the others is.</summary>
    private const int Fewer = 20_000;

    /// <summary>A stretch of about 16 KB, and the row that takes it over the edge.</summary>
    private const int Stretch = 17 * 1024;

    static AwaitedWriteTests() => Mapper.AddConversion<Note, string>(static note => note.Text());

    /// <summary>
    /// A stream that takes no synchronous write or flush, and is told of each item that is read, of which every one is
    /// written as long as the others: how far the items read are ahead of the bytes sent is what is held.
    /// </summary>
    private sealed class Meter(double size) : Stream
    {
        private long _sent;

        public int Largest { get; private set; }

        public double MostHeld { get; private set; }

        public int Flushes { get; private set; }

        public long Sent => _sent;

        public void Reading(int index) => MostHeld = Math.Max(MostHeld, (index * size) - _sent);

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override void WriteByte(byte value) => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override void Flush() => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await Task.Yield();
            _sent += count;
            Largest = Math.Max(Largest, count);
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushes++;
            return Task.CompletedTask;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>A text that tells the meter when it is read from its row.</summary>
    private sealed class Note(int index, Meter? meter)
    {
        public string Text()
        {
            meter?.Reading(index);
            return $"note {index:D7}";
        }
    }

    /// <summary>Items of a source: a number is written as an object with one text.</summary>
    private sealed class NoteSource(Meter? meter) : Source<int>
    {
        protected override IReadOnlyList<string>? Names => ["Note"];

        protected override SourceValue<int>? Find(IReadOnlyList<string> names)
            => names.Contains("Note") ? Of<string, string>((item, _) => new Note(item, meter).Text(), "Note", "Note") : null;
    }

    /// <summary>An output of a caller's own, which sends on what it holds at the same size as the library's.</summary>
    private sealed class Lines(Stream stream) : Output<MemoryStream, string, long>(LineTarget.Instance)
    {
        private sealed class LineTarget : Target<MemoryStream, string>
        {
            public static readonly LineTarget Instance = new();

            private LineTarget()
                : base(static name => name)
            {
                Put<string>(static (writer, _, value) =>
                {
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(value + "\n");
                    writer.Write(bytes, 0, bytes.Length);
                });
            }
        }

        protected override long Write(Writable<MemoryStream> items) => throw new NotSupportedException();

        protected override async Task<long> WriteAsync(Writable<MemoryStream> items, CancellationToken cancellationToken)
        {
            MemoryStream writer = new();
            long count = await items.WriteToAsync(writer, cancellationToken);
            await Send(writer, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            return count;
        }

        protected override async ValueTask Written(MemoryStream writer, CancellationToken cancellationToken)
        {
            if (writer.Length >= 16 * 1024)
            {
                await Send(writer, cancellationToken);
            }
        }

        private async Task Send(MemoryStream writer, CancellationToken cancellationToken)
        {
            byte[] held = writer.ToArray();
            writer.SetLength(0);
            await stream.WriteAsync(held, 0, held.Length, cancellationToken);
        }
    }

    /// <summary>A reader that is no <see cref="DbDataReader"/>.</summary>
    private sealed class PlainReader(DbDataReader inner) : IDataReader
    {
        public object this[int i] => inner[i];

        public object this[string name] => inner[name];

        public int Depth => inner.Depth;

        public bool IsClosed => inner.IsClosed;

        public int RecordsAffected => inner.RecordsAffected;

        public int FieldCount => inner.FieldCount;

        public void Close() => inner.Close();

        public void Dispose() => inner.Dispose();

        public bool GetBoolean(int i) => inner.GetBoolean(i);

        public byte GetByte(int i) => inner.GetByte(i);

        public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length) => inner.GetBytes(i, fieldOffset, buffer, bufferoffset, length);

        public char GetChar(int i) => inner.GetChar(i);

        public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length) => inner.GetChars(i, fieldoffset, buffer, bufferoffset, length);

        public IDataReader GetData(int i) => inner.GetData(i);

        public string GetDataTypeName(int i) => inner.GetDataTypeName(i);

        public DateTime GetDateTime(int i) => inner.GetDateTime(i);

        public decimal GetDecimal(int i) => inner.GetDecimal(i);

        public double GetDouble(int i) => inner.GetDouble(i);

        public Type GetFieldType(int i) => inner.GetFieldType(i);

        public float GetFloat(int i) => inner.GetFloat(i);

        public Guid GetGuid(int i) => inner.GetGuid(i);

        public short GetInt16(int i) => inner.GetInt16(i);

        public int GetInt32(int i) => inner.GetInt32(i);

        public long GetInt64(int i) => inner.GetInt64(i);

        public string GetName(int i) => inner.GetName(i);

        public int GetOrdinal(string name) => inner.GetOrdinal(name);

        public DataTable? GetSchemaTable() => inner.GetSchemaTable();

        public string GetString(int i) => inner.GetString(i);

        public object GetValue(int i) => inner.GetValue(i);

        public int GetValues(object[] values) => inner.GetValues(values);

        public bool IsDBNull(int i) => inner.IsDBNull(i);

        public bool NextResult() => inner.NextResult();

        public bool Read() => inner.Read();
    }

    public enum From
    {
        Table,
        Rows,
        SourceItems,
        TableAsAnObject,
        RowsAsAnObject,
        ListAsAnObject,
        AsynchronousAsAnObject,
        ReaderAsAnInterface,
        ReaderThatIsNoDbDataReader,
        ReaderAsARecord,
        View,
        ViewAsAnObject,
    }

    public enum Into
    {
        Csv,
        Json,
        Own,
    }

    private static DataTable Table(int count, Meter? meter)
    {
        DataTable table = new();
        table.Columns.Add("Note", typeof(Note));

        for (int i = 0; i < count; i++)
        {
            table.Rows.Add(new Note(i, meter));
        }

        return table;
    }

    private static List<Dictionary<string, Note>> List(int count, Meter? meter)
        => [.. Enumerable.Range(0, count).Select(i => new Dictionary<string, Note> { ["Note"] = new(i, meter) })];

    private static Output<long> Output(Into into, Stream stream)
        => into switch
        {
            Into.Csv => Csv.To(stream),
            Into.Json => IsomerAce.Json.Json.To(stream),
            _ => new Lines(stream),
        };

    private static Task<long> Write(From from, int count, Meter? meter, Output<long> output, CancellationToken cancellationToken = default)
        => from switch
        {
            From.Table => Mapper.WriteAllAsync(Table(count, meter), output, cancellationToken),
            From.Rows => Mapper.WriteAllAsync(Table(count, meter).Rows, output, cancellationToken),
            From.SourceItems => Mapper.WriteAllAsync(new NoteSource(meter).Items(Enumerable.Range(0, count)), output, cancellationToken),
            From.TableAsAnObject => Mapper.WriteAllAsync((object)Table(count, meter), output, cancellationToken),
            From.RowsAsAnObject => Mapper.WriteAllAsync((object)Table(count, meter).Rows, output, cancellationToken),
            From.ListAsAnObject => Mapper.WriteAllAsync((object)List(count, meter), output, cancellationToken),
            From.AsynchronousAsAnObject => Mapper.WriteAllAsync((object)CsvWritingKit.Async(List(count, meter)), output, cancellationToken),
            From.ReaderAsAnInterface => Mapper.WriteAllAsync((IDataReader)Table(count, meter).CreateDataReader(), output, cancellationToken),
            From.ReaderAsARecord => Mapper.WriteAllAsync((IDataRecord)Table(count, meter).CreateDataReader(), output, cancellationToken),
            From.View => Mapper.WriteAllAsync(new DataView(Table(count, meter)), output, cancellationToken),
            From.ViewAsAnObject => Mapper.WriteAllAsync((object)new DataView(Table(count, meter)), output, cancellationToken),
            _ => Mapper.WriteAllAsync((IDataReader)new PlainReader(Table(count, meter).CreateDataReader()), output, cancellationToken),
        };

    public static TheoryData<From, Into> Pairs
    {
        get
        {
            TheoryData<From, Into> pairs = [];

            foreach (From from in Enum.GetValues(typeof(From)))
            {
                foreach (Into into in Enum.GetValues(typeof(Into)))
                {
                    pairs.Add(from, into);
                }
            }

            return pairs;
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task WhatIsHeldIsAStretchHoweverManyItemsThereAre(From from, Into into)
    {
        // The length of an item, from what a few of them take more than fewer.
        Meter few = new(0);
        Meter more = new(0);
        await Write(from, 100, null, Output(into, few));
        await Write(from, 200, null, Output(into, more));
        double size = (more.Sent - few.Sent) / 100.0;

        int count = from is From.Table or From.Rows or From.SourceItems ? Many : Fewer;
        Meter meter = new(size);
        Assert.Equal(count, await Write(from, count, meter, Output(into, meter)));

        Assert.True(meter.Sent >= count * (long)size, $"{meter.Sent} bytes");
        Assert.True(meter.Largest < Stretch, $"The largest write is of {meter.Largest} bytes.");
        Assert.True(meter.MostHeld is > 0 and < Stretch, $"{meter.MostHeld} bytes are held.");
        Assert.True(meter.Flushes > 0);
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task TheAwaitedWriteGivesWhatTheOtherGives(From from, Into into)
    {
        foreach (int count in new[] { 0, 1, 3_000 })
        {
            using MemoryStream stream = new();
            Assert.Equal(count, await Write(from, count, null, Output(into, stream)));

            string[] notes = [.. Enumerable.Range(0, count).Select(i => $"note {i:D7}")];
            bool named = count > 0 || from is not (From.Rows or From.RowsAsAnObject or From.ListAsAnObject or From.AsynchronousAsAnObject);
            string expected = into switch
            {
                Into.Csv => (named ? "Note\r\n" : "") + string.Concat(notes.Select(note => note + "\r\n")),
                Into.Json => "[" + string.Join(",", notes.Select(note => $"{{\"Note\":\"{note}\"}}")) + "]",
                _ => string.Concat(notes.Select(note => note + "\n")),
            };
            Assert.Equal(expected, CsvWritingKit.Utf8.GetString(stream.ToArray()));
        }
    }

    [Theory]
    [InlineData(From.Table)]
    [InlineData(From.Rows)]
    [InlineData(From.SourceItems)]
    public async Task TheWritingStopsBetweenItems(From from)
    {
        using CancellationTokenSource source = new();
        Meter meter = new(1);
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Write(from, 0, null, Output(Into.Own, meter), cancelled.Token));

        int read = 0;
        Task<long> write = from == From.SourceItems
            ? Mapper.WriteAllAsync(new NoteSource(null).Items(Enumerable.Range(0, 10).Select(Next)), Output(Into.Own, meter), source.Token)
            : Mapper.WriteAllAsync(new Cancelling(Next).Table(from), Output(Into.Own, meter), source.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        Assert.Equal(5, read);

        int Next(int index)
        {
            if (++read == 5)
            {
                source.Cancel();
            }

            return index;
        }
    }

    /// <summary>Rows that call a function when each is read.</summary>
    private sealed class Cancelling(Func<int, int> next)
    {
        static Cancelling() => Mapper.AddConversion<Step, string>(static step => step.Take());

        private sealed class Step(int index, Func<int, int> next)
        {
            public string Take() => $"{next(index)}";
        }

        public object Table(From from)
        {
            DataTable table = new();
            table.Columns.Add("Step", typeof(Step));

            for (int i = 0; i < 10; i++)
            {
                table.Rows.Add(new Step(i, next));
            }

            return from == From.Table ? table : table.Rows;
        }
    }

    // ----- An array that is no sequence -----

    private const string Refused = "Int32[,] is an array of more than one dimension, which is not a sequence of items. Give its items as a list.";

    /// <summary>What a call throws, as it is or in its task.</summary>
    private static async Task<string> Refusal(Func<object?> call)
    {
        Exception error = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            if (call() is Task task)
            {
                await task;
            }
        });

        return Assert.IsType<InvalidOperationException>(error).Message;
    }

    [Fact]
    public async Task AnArrayOfMoreThanOneDimensionIsRefusedWhereItsItemsAreWritten()
    {
        int[,] square = { { 1, 2 }, { 3, 4 } };

        foreach (Output<string> output in new[] { Csv.ToText(), IsomerAce.Json.Json.ToText() })
        {
            Assert.Equal(Refused, await Refusal(() => Mapper.WriteAll(square, output)));
            Assert.Equal(Refused, await Refusal(() => Mapper.WriteAll((object)square, output)));
            Assert.Equal(Refused, await Refusal(() => Mapper.WriteAllAsync(square, output)));
            Assert.Equal(Refused, await Refusal(() => Mapper.WriteAllAsync((object)square, output)));
            Assert.StartsWith("Int32[,,] is", await Refusal(() => Mapper.WriteAll(new int[1, 1, 1], output)));
            Assert.StartsWith("Int32[,][] is", await Refusal(() => Mapper.WriteAll(new int[1, 1][], output)));
            Assert.StartsWith("Int32[] is an array whose first index is not 0,",
                await Refusal(() => Mapper.WriteAll((object)Array.CreateInstance(typeof(int), [2], [1]), output)));
        }

        // An array of arrays of two dimensions is a sequence, of items that cannot be written.
        Assert.StartsWith("Int32[,] cannot be written by", await Refusal(() => Mapper.WriteAll(new[] { square }, IsomerAce.Json.Json.ToText())));
    }

    [Fact]
    public async Task AnArrayOfMoreThanOneDimensionIsRefusedWhereItsItemsAreRead()
    {
        int[,] square = { { 1, 2 }, { 3, 4 } };

        Assert.Equal(Refused, await Refusal(() => Mapper<long>.MapAll(square)));
        Assert.Equal(Refused, await Refusal(() => Mapper<long>.MapAll((object)square)));
        Assert.Equal(Refused, await Refusal(() => Mapper<long>.MapAllAsync(square)));
        Assert.Equal(Refused, await Refusal(() => Mapper<long>.Stream(square).Count()));
        Assert.Equal(Refused, await Refusal(() => Mapper<long>.StreamAsync(square).GetAsyncEnumerator().MoveNextAsync().AsTask()));
    }

    private sealed class Square
    {
        public int[,] Cells { get; set; } = { { 1, 2 }, { 3, 4 } };
    }

    private sealed class Listed
    {
        public List<int>? Cells { get; set; }
    }

    private sealed class Arrayed
    {
        public int[]? Cells { get; set; }
    }

    [Fact]
    public async Task AValueThatIsAnArrayOfMoreThanOneDimensionIsNoListEither()
    {
        Dictionary<string, object?> values = new() { ["Cells"] = new int[1, 1] };

        Assert.Equal(Refused, await Refusal(() => Mapper<Listed>.Map(values)));
        Assert.Equal(Refused, await Refusal(() => Mapper<Arrayed>.Map(values)));
    }

    /// <summary>A member of the same type takes the array as it is; no other has a mapping from it.</summary>
    [Fact]
    public async Task AMemberThatIsAnArrayOfMoreThanOneDimensionIsNoList()
    {
        Square square = new();

        Assert.Same(square.Cells, Mapper<Square>.Map(square).Cells);
        Assert.Contains("There is no mapping from Int32[,] to", await Refusal(() => Mapper<Listed>.Map(square)));
        Assert.Contains("There is no mapping from Int32[,] to", await Refusal(() => Mapper<Arrayed>.Map(square)));
        Assert.Contains("There is no mapping from Int32[,] to", await Refusal(() => Mapper<List<int>>.Map(square.Cells)));
        Assert.Contains("There is no mapping from Int32[,] to", await Refusal(() => Mapper<Square, Listed>.Projection));
    }
}
