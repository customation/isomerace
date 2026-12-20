using IsomerAce.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using Xunit.Abstractions;

namespace IsomerAce.UnitTests;

/// <summary>Reading CSV: the reader, rows as objects, folding a join, large files and the errors.</summary>
public sealed class CsvTests(ITestOutputHelper output)
{
    public enum Color
    {
        Red = 1,
        Green = 2,
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public long Big { get; set; }
        public decimal Price { get; set; }
        public double Ratio { get; set; }
        public bool Flag { get; set; }
        public DateTime Moment { get; set; }
        public Guid Reference { get; set; }
        public string? Name { get; set; }
        public int? Maybe { get; set; }
        public Color Color { get; set; }
    }

    private sealed record RowRecord(int Id, long Big, decimal Price, double Ratio, bool Flag, DateTime Moment,
        Guid Reference, string? Name, int? Maybe, Color Color);

    private sealed class Order
    {
        public int Id { get; set; }
        public string? Customer { get; set; }
        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Line
    {
        public int Id { get; set; }
        public string? Product { get; set; }
    }

    private static readonly Guid Reference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");

    private const string Typed = "Id,Big,Price,Ratio,Flag,Moment,Reference,Name,Maybe,Color\n"
        + "1,9000000000,149.90,0.125,true,2011-09-08T13:01:56,7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11,Anvil,5,Green\n"
        + "2,-3,0,-2.5,false,2026-12-15,00000000-0000-0000-0000-000000000000,,,Red\n";

    private static MemoryStream Stream(string text, Encoding? encoding = null)
        => new((encoding ?? new UTF8Encoding(false)).GetBytes(text));

    private static List<string?[]> ReadAll(string text, CsvOptions? options = null)
    {
        List<string?[]> rows = [];
        using CsvReader reader = Csv.From(Stream(text), options).Open();
        while (reader.Read())
        {
            string?[] row = new string?[reader.FieldCount];
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = reader.IsDBNull(i) ? null : reader.GetString(i);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static void AssertRow(string?[] actual, params string?[] expected) => Assert.Equal((IEnumerable<string?>)expected, actual);

    [Fact]
    public void TheReaderGivesNamesAndTypedValues()
    {
        using CsvReader reader = Csv.From(Stream(Typed)).Open();

        Assert.Equal(10, reader.FieldCount);
        Assert.Equal("Big", reader.GetName(1));
        Assert.Equal(7, reader.GetOrdinal("Name"));
        Assert.True(reader.Read());
        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal(9_000_000_000, reader.GetInt64(1));
        Assert.Equal(149.90m, reader.GetDecimal(2));
        Assert.Equal(0.125, reader.GetDouble(3));
        Assert.True(reader.GetBoolean(4));
        Assert.Equal(new DateTime(2011, 9, 8, 13, 1, 56), reader.GetDateTime(5));
        Assert.Equal(Reference, reader.GetGuid(6));
        Assert.Equal("Anvil", reader.GetString(7));
        Assert.Equal(5, reader.GetFieldValue<int>(8));
        Assert.Equal("1", reader["Id"]);
        Assert.True(reader.Read());
        Assert.True(reader.IsDBNull(7));
        Assert.True(reader.IsDBNull(8));
        Assert.Equal(DBNull.Value, reader.GetValue(7));
        Assert.Equal(-2.5, reader.GetDouble(3));
        Assert.False(reader.Read());
    }

    [Fact]
    public void AnUnquotedEmptyFieldIsNullAndAQuotedOneIsEmpty()
    {
        List<string?[]> rows = ReadAll("A,B,C\n,\"\",x\n");

        AssertRow(rows[0], null, "", "x");
    }

    [Fact]
    public void QuotedFieldsHoldDelimitersQuotesAndLineEnds()
    {
        List<string?[]> rows = ReadAll("A,B\n\"a,b\",\"say \"\"hi\"\"\"\n\"line1\nline2\r\nline3\",z\n");

        AssertRow(rows[0], "a,b", "say \"hi\"");
        AssertRow(rows[1], "line1\nline2\r\nline3", "z");
    }

    [Theory]
    [InlineData("A,B\r\n1,2\r\n3,4\r\n")]
    [InlineData("A,B\n1,2\n3,4\n")]
    [InlineData("A,B\n1,2\n3,4")]
    [InlineData("A,B\r1,2\r3,4")]
    [InlineData("A,B\r\n1,2\r\n\r\n3,4")]
    public void LineEndsAndAMissingFinalLineEndAreAllRead(string text)
    {
        List<string?[]> rows = ReadAll(text);

        Assert.Equal(2, rows.Count);
        AssertRow(rows[0], "1", "2");
        AssertRow(rows[1], "3", "4");
    }

    [Fact]
    public void AByteOrderMarkIsSkipped()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("Id,Name\n1,Æble\n")];
        using CsvReader reader = Csv.From(new MemoryStream(bytes)).Open();

        Assert.Equal("Id", reader.GetName(0));
        Assert.True(reader.Read());
        Assert.Equal("Æble", reader.GetString(1));
    }

    [Fact]
    public void AUtf16FileIsRead()
    {
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Id,Name\n1,Æble\n")];
        using CsvReader reader = Csv.From(new MemoryStream(bytes)).Open();

        Assert.Equal("Name", reader.GetName(1));
        Assert.True(reader.Read());
        Assert.Equal("Æble", reader.GetString(1));
    }

    [Fact]
    public void ADifferentDelimiterIsUsed()
    {
        List<string?[]> rows = ReadAll("A;B\n1,5;\"x;y\"\n", new CsvOptions { Delimiter = ';' });

        AssertRow(rows[0], "1,5", "x;y");
    }

    [Fact]
    public void WithoutAHeaderTheColumnsAreNumberedOrNamed()
    {
        using (CsvReader numbered = Csv.From(Stream("1,2\n3,4\n"), new CsvOptions { HasHeader = false }).Open())
        {
            Assert.Equal("Column1", numbered.GetName(0));
            Assert.Equal("Column2", numbered.GetName(1));
            Assert.True(numbered.Read());
            Assert.Equal(1, numbered.GetInt32(0));
        }

        using CsvReader named = Csv.From(Stream("1,2\n3,4\n"), new CsvOptions { HasHeader = false, Columns = ["Id", "Count"] }).Open();

        Assert.Equal("Count", named.GetName(1));
        Assert.True(named.Read());
        Assert.True(named.Read());
        Assert.Equal(4, named.GetInt32(named.GetOrdinal("Count")));
        Assert.False(named.Read());
    }

    [Fact]
    public void ColumnsReplaceTheHeaderNames()
    {
        using CsvReader reader = Csv.From(Stream("x,y\n1,2\n"), new CsvOptions { Columns = ["Id", "Count"] }).Open();

        Assert.Equal("Id", reader.GetName(0));
        Assert.True(reader.Read());
        Assert.Equal(2, reader.GetInt32(1));
    }

    [Fact]
    public void RowsAreMappedOntoAClass()
    {
        List<Row> rows = [.. Mapper<Row>.Stream(Csv.From(Stream(Typed)))];

        Assert.Equal(2, rows.Count);
        Assert.Equal(1, rows[0].Id);
        Assert.Equal(9_000_000_000, rows[0].Big);
        Assert.Equal(149.90m, rows[0].Price);
        Assert.Equal(0.125, rows[0].Ratio);
        Assert.True(rows[0].Flag);
        Assert.Equal(new DateTime(2011, 9, 8, 13, 1, 56), rows[0].Moment);
        Assert.Equal(Reference, rows[0].Reference);
        Assert.Equal("Anvil", rows[0].Name);
        Assert.Equal(5, rows[0].Maybe);
        Assert.Equal(Color.Green, rows[0].Color);
        Assert.Null(rows[1].Name);
        Assert.Null(rows[1].Maybe);
        Assert.Equal(Color.Red, rows[1].Color);
        Assert.Equal(new DateTime(2026, 12, 15), rows[1].Moment);
    }

    [Fact]
    public void RowsAreMappedOntoAPositionalRecord()
    {
        List<RowRecord> rows = [.. Mapper<RowRecord>.Stream(Csv.From(Stream(Typed)))];

        Assert.Equal(2, rows.Count);
        Assert.Equal(new RowRecord(1, 9_000_000_000, 149.90m, 0.125, true, new DateTime(2011, 9, 8, 13, 1, 56), Reference, "Anvil", 5, Color.Green), rows[0]);
        Assert.Null(rows[1].Name);
        Assert.Equal(-2.5, rows[1].Ratio);
    }

    [Fact]
    public async Task RowsAreMappedAsynchronously()
    {
        List<Row> rows = [];
        await foreach (Row row in Mapper<Row>.StreamAsync(Csv.From(Stream(Typed))))
        {
            rows.Add(row);
        }

        Assert.Equal(2, rows.Count);
        Assert.Equal("Anvil", rows[0].Name);
    }

    [Fact]
    public void AJoinShapedFileIsFoldedIntoOrdersWithLines()
    {
        string text = "Id,Customer,LinesId,LinesProduct\n1,Ann,10,Anvil\n1,Ann,11,Saw\n2,Bob,12,Drill\n2,Bob,,\n";

        using CsvReader reader = Csv.From(Stream(text)).Open();
        List<Order> orders = Mapper<Order>.MapAll(reader);

        Assert.Equal(2, orders.Count);
        Assert.Equal("Ann", orders[0].Customer);
        Assert.Equal(["Anvil", "Saw"], orders[0].Lines.Select(line => line.Product));
        Assert.Equal(12, orders[1].Lines[0].Id);
    }

    [Fact]
    public void AFileOfManyRowsIsReadValueByValue()
    {
        const int Count = 200_000;
        MemoryStream stream = new();
        using (StreamWriter writer = new(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { NewLine = "\r\n" })
        {
            writer.WriteLine("Id,Name,Note,Amount,Maybe");
            for (int i = 0; i < Count; i++)
            {
                writer.Write(i.ToString(CultureInfo.InvariantCulture));
                writer.Write(",\"name, ");
                writer.Write(i.ToString(CultureInfo.InvariantCulture));
                writer.Write("\",\"a \"\"quoted\"\"\nnote ");
                writer.Write(i % 7);
                writer.Write("\",");
                writer.Write((i * 0.25m).ToString(CultureInfo.InvariantCulture));
                writer.Write(',');
                writer.WriteLine(i % 3 == 0 ? "" : (i * 2L).ToString(CultureInfo.InvariantCulture));
            }
        }

        stream.Position = 0;
        int index = 0;
        using CsvReader reader = Csv.From(stream).Open();
        while (reader.Read())
        {
            Assert.Equal(index, reader.GetInt32(0));
            Assert.Equal("name, " + index, reader.GetString(1));
            Assert.Equal("a \"quoted\"\nnote " + (index % 7), reader.GetString(2));
            Assert.Equal(index * 0.25m, reader.GetDecimal(3));
            if (index % 3 == 0)
            {
                Assert.True(reader.IsDBNull(4));
            }
            else
            {
                Assert.Equal(index * 2L, reader.GetInt64(4));
            }

            index++;
        }

        Assert.Equal(Count, index);
    }

    [Fact]
    public void ARowFarLargerThanTheBufferIsRead()
    {
        string big = new('x', 700_000);
        string text = "A,B,C\n1,\"" + big + "\",2\n3,short,4\n";
        List<string?[]> rows = ReadAll(text);

        Assert.Equal(2, rows.Count);
        Assert.Equal(big, rows[0][1]);
        AssertRow(rows[1], "3", "short", "4");
    }

    [Fact]
    public void AFileOnDiskIsRead()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, Typed);
            using (CsvReader reader = Csv.File(path).Open())
            {
                Assert.True(reader.Read());
                Assert.Equal("Anvil", reader.GetString(7));
            }

            Assert.Equal(2, Mapper<Row>.Stream(Csv.File(path)).Count());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AStreamIsLeftOpenOnRequest()
    {
        MemoryStream stream = Stream(Typed);
        using (CsvReader reader = Csv.From(stream, leaveOpen: true).Open())
        {
            while (reader.Read())
            {
            }
        }

        Assert.True(stream.CanRead);
        Csv.From(stream).Open().Dispose();
        Assert.False(stream.CanRead);
    }

    [Fact]
    public void TheWrongNumberOfFieldsNamesTheLine()
    {
        FormatException error = Assert.Throws<FormatException>(() => ReadAll("A,B\n1,2\n3\n"));

        Assert.Contains("Line 3", error.Message);
    }

    [Fact]
    public void AnUnclosedQuoteNamesTheLine()
    {
        FormatException error = Assert.Throws<FormatException>(() => ReadAll("A,B\n1,\"abc\n2,3\n"));

        Assert.Contains("line 2", error.Message);
    }

    [Fact]
    public void TextAfterAClosingQuoteNamesTheLine()
    {
        FormatException error = Assert.Throws<FormatException>(() => ReadAll("A,B\n1,\"abc\"x\n"));

        Assert.Contains("Line 2", error.Message);
    }

    [Fact]
    public void AValueThatDoesNotParseNamesTheLineAndColumn()
    {
        Exception error = Assert.ThrowsAny<Exception>(() => Mapper<Row>.Stream(Csv.From(Stream("Id,Name\n1,a\nabc,b\n"))).ToList());

        string message = error.ToString();
        Assert.Contains("Line 3", message);
        Assert.Contains("Id", message);
    }

    [Fact]
    public void AnEmptyFileHasNoRows()
    {
        Assert.Empty(Mapper<Row>.Stream(Csv.From(Stream(""))));
        using CsvReader reader = Csv.From(Stream("")).Open();
        Assert.False(reader.Read());
    }

    [Fact]
    public void AScalarColumnIsReadAsValues()
    {
        Assert.Equal([1, 2, 3], Mapper<int>.Stream(Csv.From(Stream("N\n1\n2\n3\n"))));
    }

    [Fact]
    public void ADbDataReaderTypeIsReturned()
    {
        using DbDataReader reader = Csv.From(Stream(Typed)).Open();

        Assert.Equal(typeof(string), reader.GetFieldType(0));
    }

    // ===== Asynchronous reads, row-sized reads, float text, bytes that are not UTF-8, the tokenizer =====

    private sealed class Pair
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    /// <summary>A stream whose synchronous reads throw: the asynchronous ones read from the bytes.</summary>
    private sealed class AsyncOnlyStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream _inner = new(bytes);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("A synchronous read.");

#if !NETFRAMEWORK
        public override int Read(Span<byte> buffer) => throw new InvalidOperationException("A synchronous read.");

#endif
        public override int ReadByte() => throw new InvalidOperationException("A synchronous read.");

#if !NETFRAMEWORK
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => _inner.ReadAsync(buffer, cancellationToken);

#endif
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.ReadAsync(buffer, offset, count, cancellationToken);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static async Task<List<Pair>> ReadAllAsync(byte[] bytes, CsvOptions? options)
    {
        List<Pair> rows = [];
        await foreach (Pair row in Mapper<Pair>.StreamAsync(Csv.From(new AsyncOnlyStream(bytes), options)))
        {
            rows.Add(row);
        }

        return rows;
    }

    private static void AssertPairs(List<Pair> rows)
    {
        Assert.Equal([1, 2], rows.Select(row => row.Id));
        Assert.Equal(["Ærlig", "b"], rows.Select(row => row.Name));
    }

    [Fact]
    public async Task ReadAsyncNeverReadsTheStreamSynchronouslyHeaderIncluded()
    {
        const string Text = "Id,Name\n1,Ærlig\n2,b\n";
        UTF8Encoding utf8 = new(false);

        // With a header, a UTF-8 mark and without one.
        AssertPairs(await ReadAllAsync(utf8.GetBytes(Text), null));
        AssertPairs(await ReadAllAsync([0xEF, 0xBB, 0xBF, .. utf8.GetBytes(Text)], null));

        // Without a header.
        AssertPairs(await ReadAllAsync(utf8.GetBytes("1,Ærlig\n2,b\n"), new CsvOptions { HasHeader = false, Columns = ["Id", "Name"] }));

        // With a UTF-16 mark, either order.
        AssertPairs(await ReadAllAsync([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Text)], null));
        AssertPairs(await ReadAllAsync([.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Text)], null));

        // With an encoding named.
        AssertPairs(await ReadAllAsync(Encoding.Latin1.GetBytes(Text), new CsvOptions { Encoding = Encoding.Latin1 }));
        AssertPairs(await ReadAllAsync(Encoding.Unicode.GetBytes(Text), new CsvOptions { Encoding = Encoding.Unicode }));

        // Empty, header only, and a header that is not UTF-8 in a file of one byte.
        Assert.Empty(await ReadAllAsync([], null));
        Assert.Empty(await ReadAllAsync(utf8.GetBytes("Id,Name\n"), null));
        Assert.Empty(await ReadAllAsync(utf8.GetBytes("Id,Name"), null));
        await Assert.ThrowsAsync<FormatException>(() => ReadAllAsync([0xFF], null));
    }

    [Fact]
    public async Task ReadAsyncOfAPathReadsTheFileAsynchronously()
    {
        string path = Path.Combine(Path.GetTempPath(), "isomerace-" + Guid.NewGuid().ToString("N") + ".csv");
        await File.WriteAllTextAsync(path, "Id,Name\n1,Ærlig\n2,b\n", new UTF8Encoding(false));
        try
        {
            List<Pair> rows = [];
            await foreach (Pair row in Mapper<Pair>.StreamAsync(Csv.File(path)))
            {
                rows.Add(row);
            }

            AssertPairs(rows);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Hands out one row to each read, however much room the read offers, and
    /// notes the size of every buffer it is asked to fill.
    /// </summary>
    private sealed class RowAtATimeStream(byte[][] rows) : Stream
    {
        private int _row;
        private int _offset;

        public HashSet<int> BufferSizes { get; } = [];

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Note(buffer.Length, count);
            return Next(buffer.AsSpan(offset, count));
        }

#if !NETFRAMEWORK
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Assert.True(System.Runtime.InteropServices.MemoryMarshal.TryGetArray(buffer, out ArraySegment<byte> segment));
            Note(segment.Array!.Length, buffer.Length);
            return new ValueTask<int>(Next(buffer.Span));
        }
#else
        // .NET Framework streams have the array forms only.
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Note(buffer.Length, count);
            return Task.FromResult(Next(buffer.AsSpan(offset, count)));
        }
#endif

        /// <summary>The small reads that look for a byte order mark are not the parser's buffer.</summary>
        private void Note(int bufferLength, int count)
        {
            if (count >= 1024)
            {
                BufferSizes.Add(bufferLength);
            }
        }

        private int Next(Span<byte> target)
        {
            if (_row == rows.Length)
            {
                return 0;
            }

            byte[] row = rows[_row];
            int count = Math.Min(target.Length, row.Length - _offset);
            row.AsSpan(_offset, count).CopyTo(target);
            _offset += count;

            if (_offset == row.Length)
            {
                _row++;
                _offset = 0;
            }

            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[][] BigRows(int count, int size)
    {
        UTF8Encoding utf8 = new(false);
        byte[][] rows = new byte[count + 1][];
        rows[0] = utf8.GetBytes("Id,Name\n");

        for (int i = 1; i <= count; i++)
        {
            rows[i] = utf8.GetBytes($"{i},{new string((char)('a' + i % 26), size)}\n");
        }

        return rows;
    }

    [Fact]
    public async Task RowsOfSeventyKilobytesHandedOutOneToAReadAreReadAndTheBufferDoesNotGrow()
    {
        const int Count = 12;
        const int Size = 70_000;

        RowAtATimeStream sync = new(BigRows(Count, Size));
        List<Pair> rows = [.. Mapper<Pair>.Stream(Csv.From(sync))];

        Assert.Equal(Count, rows.Count);
        Assert.All(rows.Select((row, i) => (row, i)), item =>
        {
            Assert.Equal(item.i + 1, item.row.Id);
            Assert.Equal(new string((char)('a' + (item.i + 1) % 26), Size), item.row.Name);
        });

        // A row of this size is more than half of the first buffer, and each read brings one row:
        // a finished row has to be left behind, not carried along, or the buffer doubles.
        int first = Assert.Single(sync.BufferSizes);
        Assert.True(Size > first / 2, $"The first buffer is {first} bytes; the test wants rows of more than half of it.");

        RowAtATimeStream async = new(BigRows(Count, Size));
        List<Pair> asyncRows = [];
        await foreach (Pair row in Mapper<Pair>.StreamAsync(Csv.From(async)))
        {
            asyncRows.Add(row);
        }

        Assert.Equal(Count, asyncRows.Count);
        Assert.Equal(first, Assert.Single(async.BufferSizes));
    }

    [Fact]
    public void ARowLargerThanHalfTheBufferStillGrowsItWhenItAloneNeedsMore()
    {
        const int Size = 300_000;
        RowAtATimeStream stream = new(BigRows(3, Size));

        List<Pair> rows = [.. Mapper<Pair>.Stream(Csv.From(stream))];

        Assert.Equal(3, rows.Count);
        Assert.Equal(Size, rows[2].Name!.Length);
        Assert.True(stream.BufferSizes.Max() > Size);
    }

    [Fact]
    public void AFloatOrDoubleFieldTakesNoWhiteSpaceButSpacesAndTabsAndStillReadsNaNAndInfinity()
    {
        using CsvReader reader = Csv.From(Stream("V\n 1.5 \n\t-2.25e1\t\nNaN\nInfinity\n-Infinity\n")).Open();

        double[] expected = [1.5, -22.5, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
        foreach (double value in expected)
        {
            Assert.True(reader.Read());
            Assert.Equal(value, reader.GetDouble(0));
            Assert.Equal((float)value, reader.GetFloat(0));
        }

        foreach (string bad in new[] { "\"\u000B1.5\"", "\"1.5\u000C\"", "\"\n1.5\"", "\"1.5\r\n\"", "\"\u00A01.5\"", "\"1.5\u2003\"", "\"1 .5\"" })
        {
            using CsvReader other = Csv.From(Stream("V\n" + bad + "\n")).Open();
            Assert.True(other.Read());
            Assert.Throws<FormatException>(() => other.GetDouble(0));
            Assert.Throws<FormatException>(() => other.GetFloat(0));
        }
    }

    [Fact]
    public void ALatin1ByteInAFieldIsAFormatExceptionNamingTheLineAndTheColumn()
    {
        byte[] bytes = [.. "Id,Name\n1,ok\n2,caf"u8, 0xE9, .. "\n"u8];
        using CsvReader reader = Csv.From(new MemoryStream(bytes)).Open();

        Assert.True(reader.Read());
        Assert.Equal("ok", reader.GetString(1));
        Assert.True(reader.Read());
        Assert.Equal(2, reader.GetInt32(0));

        FormatException error = Assert.Throws<FormatException>(() => reader.GetString(1));
        Assert.Contains("Line 3", error.Message);
        Assert.Contains("'Name'", error.Message);
        Assert.Contains("UTF-8", error.Message);
        Assert.Throws<FormatException>(() => reader.GetValue(1));

        // Mapped to objects, the same error stops the read.
        Exception mapped = Assert.ThrowsAny<Exception>(() => Mapper<Pair>.Stream(Csv.From(new MemoryStream(bytes))).ToList());
        Assert.Contains("Line 3, column 'Name': the field is not valid UTF-8", mapped.ToString());

        // Named, the file is read.
        using CsvReader latin1 = Csv.From(new MemoryStream(bytes), new CsvOptions { Encoding = Encoding.Latin1 }).Open();
        Assert.True(latin1.Read());
        Assert.True(latin1.Read());
        Assert.Equal("café", latin1.GetString(1));
    }

    [Fact]
    public void ALatin1ByteInTheHeaderIsAFormatExceptionNamingTheColumnByItsPosition()
    {
        byte[] bytes = [.. "Id,Na"u8, 0xE9, .. "me\n1,a\n"u8];

        FormatException error = Assert.Throws<FormatException>(() => Csv.From(new MemoryStream(bytes)).Open());

        Assert.Contains("Line 1", error.Message);
        Assert.Contains("column 2", error.Message);
        Assert.Contains("UTF-8", error.Message);

        using CsvReader latin1 = Csv.From(new MemoryStream(bytes), new CsvOptions { Encoding = Encoding.Latin1 }).Open();
        Assert.Equal("Naéme", latin1.GetName(1));
    }

    [Fact]
    public async Task ALatin1ByteIsTheSameErrorWhenReadAsynchronously()
    {
        byte[] bytes = [.. "Id,Name\n1,caf"u8, 0xE9, .. "\n"u8];

        Exception error = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (Pair row in Mapper<Pair>.StreamAsync(Csv.From(new MemoryStream(bytes))))
            {
                Assert.NotNull(row);
            }
        });

        Assert.Contains("Line 2, column 'Name': the field is not valid UTF-8", error.ToString());
    }

    [Fact]
    public void TheTokenizerReportsWhetherItRunsWithVectors()
    {
#if NET8_0_OR_GREATER
        output.WriteLine("Vector256.IsHardwareAccelerated = " + System.Runtime.Intrinsics.Vector256.IsHardwareAccelerated);
#else
        output.WriteLine("Vector256 is not available on .NET Framework");
#endif

        // The same text, read the same way whichever path the tokenizer takes.
        StringBuilder text = new("Id,Name\n");
        for (int i = 0; i < 2000; i++)
        {
            text.Append(i).Append(",\"a, \"\"b\"\" ").Append('x', i % 70).Append("\"\n");
        }

        List<Pair> rows = [.. Mapper<Pair>.Stream(Csv.From(Stream(text.ToString())))];

        Assert.Equal(2000, rows.Count);
        Assert.Equal("a, \"b\" " + new string('x', 1999 % 70), rows[1999].Name);
    }
}
