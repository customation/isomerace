using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using nietras.SeparatedValues;
using System.Globalization;
using System.Text;
using Alias = Customation.IsomerAce.Data;

namespace Customation.IsomerAce.Benchmarks;

// CsvHelper 34 reads records through a mapper its source generator writes for a partial class with this attribute.
[global::CsvHelper.CsvRecord]
public sealed partial class CsvRow
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Price { get; set; }

    public DateTime Created { get; set; }

    public bool Active { get; set; }

    public Guid Key { get; set; }
}

/// <summary>
/// A CSV file of 100,000 rows and six columns (int, text, decimal, a UTC
/// date and time, bool, Guid) read from memory into one object per row.
/// About one name in ten is quoted, with a comma and a doubled quote in it.
/// </summary>
/// <remarks>
/// Every contender reads the whole file, builds a <see cref="CsvRow"/> per
/// row and returns a checksum over every field of every row, so no parser can
/// skip a field and no list of objects is kept. The hand-written reader is
/// what one writes without a library: a StreamReader and a splitter that
/// knows about quotes. Sep, Sylvan and the IsomerAce reader build the objects
/// by hand, from typed getters by ordinal; IsomerAce and CsvHelper map to the
/// class themselves.
/// </remarks>
[MemoryDiagnoser]
public class CsvBenchmarks
{
    private const int RowCount = 100_000;

    private byte[] _bytes = null!;

    [GlobalSetup]
    public void Setup()
    {
        StringBuilder text = new();
        text.Append("Id,Name,Price,Created,Active,Key\n");
        Random random = new(12345);
        DateTime start = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        for (int i = 1; i <= RowCount; i++)
        {
            string name = i % 10 == 0 ? $"\"Smith, \"\"{i}\"\" & Sons\"" : $"Customer {i}";
            decimal price = random.Next(0, 10_000_000) / 100m;
            DateTime created = start.AddSeconds(i * 37L);
            byte[] guid = new byte[16];
            random.NextBytes(guid);

            text.Append(i.ToString(CultureInfo.InvariantCulture)).Append(',').Append(name).Append(',')
                .Append(price.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(created.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append(',')
                .Append(i % 3 == 0 ? "false" : "true").Append(',')
                .Append(new Guid(guid).ToString()).Append('\n');
        }

        _bytes = new UTF8Encoding(false).GetBytes(text.ToString());

        long expected = HandWritten();
        Check.Same(expected,
            ("IsomerAce", ReadIsomerAce()),
            ("IsomerAce, reader", IsomerAceReader()),
            ("Sep", ReadSep()),
            ("Sylvan", ReadSylvan()),
            ("CsvHelper", ReadCsvHelper()),
            ("CsvHelper, by ordinal", ReadCsvHelperOrdinal()));
    }

    private MemoryStream Open() => new(_bytes, writable: false);

    /// <summary>Folds one row into the checksum: every field takes part.</summary>
    private static long Add(long sum, CsvRow row)
        => unchecked(sum + row.Id + row.Name.Length + (long)(row.Price * 100m) + row.Created.Ticks / 10_000_000
            + (row.Active ? 1 : 0) + row.Key.GetHashCode());

    /// <summary>The fields of one line, in a list that is reused: quotes opened, commas inside them kept, "" read as ".</summary>
    private static void Split(string line, List<string> fields)
    {
        fields.Clear();
        StringBuilder field = new();
        bool quoted = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < line.Length && line[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else
            {
                field.Append(c);
            }
        }

        fields.Add(field.ToString());
    }

    [Benchmark(Baseline = true, Description = "Hand-written: ReadLine and a quote-aware split")]
    public long HandWritten()
    {
        using StreamReader reader = new(Open(), Encoding.UTF8);
        CultureInfo culture = CultureInfo.InvariantCulture;
        List<string> fields = new(6);
        long sum = 0;

        reader.ReadLine();
        while (reader.ReadLine() is string line)
        {
            Split(line, fields);
            sum = Add(sum, new CsvRow
            {
                Id = int.Parse(fields[0], culture),
                Name = fields[1],
                Price = decimal.Parse(fields[2], culture),
                Created = DateTime.Parse(fields[3], culture, DateTimeStyles.RoundtripKind),
                Active = bool.Parse(fields[4]),
                Key = Guid.Parse(fields[5]),
            });
        }

        return sum;
    }

    [Benchmark(Description = "IsomerAce")]
    public long ReadIsomerAce()
    {
        using MemoryStream stream = Open();
        long sum = 0;

        foreach (CsvRow row in Csv.Read<CsvRow>(stream))
        {
            sum = Add(sum, row);
        }

        return sum;
    }

    [Benchmark(Description = "IsomerAce, reader")]
    public long IsomerAceReader()
    {
        using MemoryStream stream = Open();
        using Alias.CsvReader reader = Csv.Read(stream);
        long sum = 0;

        while (reader.Read())
        {
            sum = Add(sum, new CsvRow
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Price = reader.GetDecimal(2),
                Created = reader.GetDateTime(3),
                Active = reader.GetBoolean(4),
                Key = reader.GetGuid(5),
            });
        }

        return sum;
    }

    [Benchmark(Description = "Sep")]
    public long ReadSep()
    {
        using MemoryStream stream = Open();
        using SepReader reader = nietras.SeparatedValues.Sep.New(',').Reader(options => options with { Unescape = true }).From(stream);
        long sum = 0;

        foreach (SepReader.Row row in reader)
        {
            sum = Add(sum, new CsvRow
            {
                Id = row[0].Parse<int>(),
                Name = row[1].ToString(),
                Price = row[2].Parse<decimal>(),
                // Sep's Parse<DateTime> turns a Z into local time; this reads it as it is written (kind Utc), as the others do.
                Created = DateTime.Parse(row[3].Span, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                Active = row[4].Parse<bool>(),
                Key = row[5].Parse<Guid>(),
            });
        }

        return sum;
    }

    [Benchmark(Description = "Sylvan")]
    public long ReadSylvan()
    {
        using MemoryStream stream = Open();
        using StreamReader text = new(stream, Encoding.UTF8);
        using Sylvan.Data.Csv.CsvDataReader reader = Sylvan.Data.Csv.CsvDataReader.Create(text);
        long sum = 0;

        while (reader.Read())
        {
            sum = Add(sum, new CsvRow
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Price = reader.GetDecimal(2),
                Created = reader.GetDateTime(3),
                Active = reader.GetBoolean(4),
                Key = reader.GetGuid(5),
            });
        }

        return sum;
    }

    [Benchmark(Description = "CsvHelper")]
    public long ReadCsvHelper()
    {
        using MemoryStream stream = Open();
        using global::CsvHelper.CsvReader reader = global::CsvHelper.CsvReader.Create(stream);
        long sum = 0;

        foreach (CsvRow row in reader.GetRecords<CsvRow>())
        {
            sum = Add(sum, row);
        }

        return sum;
    }

    [Benchmark(Description = "CsvHelper, by ordinal")]
    public long ReadCsvHelperOrdinal()
    {
        using MemoryStream stream = Open();
        using global::CsvHelper.CsvReader reader = global::CsvHelper.CsvReader.Create(stream);
        long sum = 0;

        reader.ReadHeader();
        while (reader.Read())
        {
            sum = Add(sum, new CsvRow
            {
                Id = reader.Parse<int>(0),
                Name = reader.GetString(1),
                Price = reader.Parse<decimal>(2),
                Created = reader.Parse<DateTime>(3),
                Active = reader.Parse<bool>(4),
                Key = reader.Parse<Guid>(5),
            });
        }

        return sum;
    }
}
