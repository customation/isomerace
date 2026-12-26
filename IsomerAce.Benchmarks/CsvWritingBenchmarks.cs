using BenchmarkDotNet.Attributes;
using IsomerAce.Data;
using nietras.SeparatedValues;
using System.Collections;
using System.Collections.ObjectModel;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace IsomerAce.Benchmarks;

/// <summary>
/// 100,000 objects of six members (int, text, decimal, a UTC date and time, bool, Guid) written as a CSV file to a
/// memory stream that is used again, with a header. About one name in ten needs quotes, for a comma and a quote in it.
/// </summary>
/// <remarks>
/// Every contender writes a file that reads back as the same values, which is checked once before the runs. The
/// first hand-written writer is what one writes without a library: a StreamWriter and a string for each value. The
/// second formats each value into memory on the stack. Sep is handed each value by hand; IsomerAce and CsvHelper map
/// the class themselves. Sylvan writes a data reader and not objects, so it has a pair of its own, with a hand-written
/// reader over the same objects.
/// </remarks>
[MemoryDiagnoser]
public class CsvWritingBenchmarks
{
    private const int RowCount = 100_000;
    private const string Header = "Id,Name,Price,Created,Active,Key";
    private const string DateFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK";

    private readonly MemoryStream _stream = new(16 * 1024 * 1024);
    private List<CsvRow> _rows = null!;

    [GlobalSetup]
    public void Setup()
    {
        Random random = new(12345);
        DateTime start = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        _rows = new List<CsvRow>(RowCount);

        for (int i = 1; i <= RowCount; i++)
        {
            byte[] guid = new byte[16];
            random.NextBytes(guid);
            _rows.Add(new CsvRow
            {
                Id = i,
                Name = i % 10 == 0 ? $"Smith, \"{i}\" & Sons" : $"Customer {i}",
                Price = random.Next(0, 10_000_000) / 100m,
                Created = start.AddSeconds(i * 37L),
                Active = i % 3 != 0,
                Key = new Guid(guid),
            });
        }

        Check.Same(ReadBack("Hand-written: StreamWriter", HandWritten),
            Read("Hand-written, spans", HandWrittenSpans),
            Read("IsomerAce", WriteIsomerAce),
            Read("Sep", WriteSep),
            Read("CsvHelper", WriteCsvHelper),
            Read("IsomerAce, from a reader", WriteIsomerAceReader),
            Read("Sylvan, from a reader", WriteSylvan));
    }

    private (string Name, long Sum) Read(string name, Func<long> write) => (name, ReadBack(name, write));

    /// <summary>A checksum over every field of what the contender wrote. The size of the file goes to the log.</summary>
    private long ReadBack(string name, Func<long> write)
    {
        write();
        Console.WriteLine($"// File size, {name}: {_stream.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes");
        long sum = 0;

        foreach (CsvRow row in Mapper<CsvRow>.Stream(Csv.From(new MemoryStream(_stream.GetBuffer(), 0, (int)_stream.Length))))
        {
            sum = unchecked((sum * 31) + row.Id + row.Name.GetHashCode() + row.Price.GetHashCode() + row.Created.Ticks
                + (row.Active ? 1 : 0) + row.Key.GetHashCode());
        }

        return sum;
    }

    private MemoryStream Empty()
    {
        _stream.SetLength(0);
        return _stream;
    }

    private StreamWriter Text() => new(Empty(), new UTF8Encoding(false), 16 * 1024, leaveOpen: true) { NewLine = "\r\n" };

    [Benchmark(Baseline = true, Description = "Hand-written: StreamWriter")]
    public long HandWritten()
    {
        CultureInfo culture = CultureInfo.InvariantCulture;

        using (StreamWriter writer = Text())
        {
            writer.WriteLine(Header);

            foreach (CsvRow row in _rows)
            {
                writer.Write(row.Id.ToString(culture));
                writer.Write(',');
                WriteQuoted(writer, row.Name);
                writer.Write(',');
                writer.Write(row.Price.ToString(culture));
                writer.Write(',');
                writer.Write(row.Created.ToString(DateFormat, culture));
                writer.Write(',');
                writer.Write(row.Active ? "true" : "false");
                writer.Write(',');
                writer.WriteLine(row.Key.ToString());
            }
        }

        return _stream.Length;
    }

    [Benchmark(Description = "Hand-written: spans into a StreamWriter")]
    public long HandWrittenSpans()
    {
        CultureInfo culture = CultureInfo.InvariantCulture;
        Span<char> text = stackalloc char[64];

        using (StreamWriter writer = Text())
        {
            writer.WriteLine(Header);

            foreach (CsvRow row in _rows)
            {
                row.Id.TryFormat(text, out int length, default, culture);
                writer.Write(text[..length]);
                writer.Write(',');
                WriteQuoted(writer, row.Name);
                writer.Write(',');
                row.Price.TryFormat(text, out length, default, culture);
                writer.Write(text[..length]);
                writer.Write(',');
                row.Created.TryFormat(text, out length, DateFormat, culture);
                writer.Write(text[..length]);
                writer.Write(',');
                writer.Write(row.Active ? "true" : "false");
                writer.Write(',');
                row.Key.TryFormat(text, out length);
                writer.WriteLine(text[..length]);
            }
        }

        return _stream.Length;
    }

    private static void WriteQuoted(StreamWriter writer, string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            writer.Write(value);
            return;
        }

        writer.Write('"');
        writer.Write(value.Replace("\"", "\"\""));
        writer.Write('"');
    }

    [Benchmark(Description = "IsomerAce")]
    public long WriteIsomerAce() => Mapper.WriteAll(_rows, Csv.To(Empty()));

    [Benchmark(Description = "Sep")]
    public long WriteSep()
    {
        using (SepWriter writer = nietras.SeparatedValues.Sep.New(',').Writer(options => options with { Escape = true }).To(Empty(), leaveOpen: true))
        {
            Span<char> text = stackalloc char[64];

            foreach (CsvRow item in _rows)
            {
                using SepWriter.Row row = writer.NewRow();
                row["Id"].Format(item.Id);
                row["Name"].Set(item.Name);
                row["Price"].Format(item.Price);
                item.Created.TryFormat(text, out int length, DateFormat, CultureInfo.InvariantCulture);
                row["Created"].Set(text[..length]);
                row["Active"].Set(item.Active ? "true" : "false");
                row["Key"].Format(item.Key);
            }
        }

        return _stream.Length;
    }

    [Benchmark(Description = "CsvHelper")]
    public long WriteCsvHelper()
    {
        using (global::CsvHelper.CsvWriter writer = global::CsvHelper.CsvWriter.Create(Empty(), leaveOpen: true))
        {
            writer.WriteRecords(_rows);
        }

        return _stream.Length;
    }

    [Benchmark(Description = "IsomerAce, from a reader")]
    public long WriteIsomerAceReader()
    {
        using RowReader reader = new(_rows);
        return Mapper.WriteAll(reader, Csv.To(Empty()));
    }

    [Benchmark(Description = "Sylvan, from a reader")]
    public long WriteSylvan()
    {
        using (RowReader reader = new(_rows))
        using (StreamWriter text = Text())
        using (Sylvan.Data.Csv.CsvDataWriter writer = Sylvan.Data.Csv.CsvDataWriter.Create(text))
        {
            writer.Write(reader);
        }

        return _stream.Length;
    }

    /// <summary>The objects as a data reader, with a typed getter for each column and nothing boxed.</summary>
    private sealed class RowReader(List<CsvRow> rows) : DbDataReader, IDbColumnSchemaGenerator
    {
        private static readonly string[] Names = Header.Split(',');
        private static readonly Type[] Types = [typeof(int), typeof(string), typeof(decimal), typeof(DateTime), typeof(bool), typeof(Guid)];

        private int _index = -1;

        public ReadOnlyCollection<DbColumn> GetColumnSchema() => new([.. Names.Select((name, ordinal) => new Column(name, ordinal))]);

        private sealed class Column : DbColumn
        {
            public Column(string name, int ordinal)
            {
                ColumnName = name;
                ColumnOrdinal = ordinal;
                DataType = Types[ordinal];
                DataTypeName = Types[ordinal].Name;
                AllowDBNull = false;
            }
        }

        public override bool Read() => ++_index < rows.Count;

        public override int FieldCount => Names.Length;

        public override string GetName(int ordinal) => Names[ordinal];

        public override Type GetFieldType(int ordinal) => Types[ordinal];

        public override string GetDataTypeName(int ordinal) => Types[ordinal].Name;

        public override int GetOrdinal(string name) => Array.IndexOf(Names, name);

        public override bool IsDBNull(int ordinal) => false;

        public override int GetInt32(int ordinal) => rows[_index].Id;

        public override string GetString(int ordinal) => rows[_index].Name;

        public override decimal GetDecimal(int ordinal) => rows[_index].Price;

        public override DateTime GetDateTime(int ordinal) => rows[_index].Created;

        public override bool GetBoolean(int ordinal) => rows[_index].Active;

        public override Guid GetGuid(int ordinal) => rows[_index].Key;

        public override object GetValue(int ordinal)
            => ordinal switch
            {
                0 => rows[_index].Id,
                1 => rows[_index].Name,
                2 => rows[_index].Price,
                3 => rows[_index].Created,
                4 => rows[_index].Active,
                _ => rows[_index].Key,
            };

        public override int GetValues(object[] values) => throw new NotSupportedException();

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => GetValue(GetOrdinal(name));

        public override int Depth => 0;

        public override bool HasRows => rows.Count > 0;

        public override bool IsClosed => false;

        public override int RecordsAffected => -1;

        public override bool NextResult() => false;

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override long GetInt64(int ordinal) => throw new NotSupportedException();
    }
}
