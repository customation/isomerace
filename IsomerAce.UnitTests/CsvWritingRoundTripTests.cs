using System.Net;
using System.Numerics;
using System.Reflection;
using System.Text;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// Random values of every type of member, written by each output and read back by the library's own reader with
/// the same options: every value must come back equal, a null as null and an empty string as one.
/// </summary>
public sealed class CsvWritingRoundTripTests
{
    private const int RowCount = 3_000;

    public enum Level
    {
        Low = -1,
        Middle = 5,
        High = 1_000,
    }

    [Flags]
    public enum Rights : byte
    {
        None = 0,
        Read = 1,
        Write = 2,
        Delete = 4,
    }

    public sealed class Place
    {
        public string? City { get; set; }

        public int? Floor { get; set; }

        public Position? Position { get; set; }
    }

    public sealed class Position
    {
        public double North { get; set; }

        public double East { get; set; }
    }

    public struct Size
    {
        public int Width { get; set; }

        public int Height;

        public Uri? Source { get; set; }
    }

    public readonly record struct Spot(double X, double Y);

    /// <summary>A struct that only its constructor sets, with structs inside it.</summary>
    public readonly struct Parcel(string? label, Spot at, Size? size)
    {
        public string? Label { get; } = label;

        public Spot At { get; } = at;

        public Size? Size { get; } = size;
    }

    /// <summary>A class inside a struct, with a struct inside it.</summary>
    public struct Yard
    {
        public Gate? Gate { get; set; }

        public int Number { get; set; }
    }

    public sealed class Gate
    {
        public Spot Hinge { get; set; }

        public int Code { get; set; }
    }

    public sealed record Owner(string Name, Version Since)
    {
        public Spot? Home { get; set; }
    }

    internal sealed class Row
    {
        public int Id { get; set; }

        public string? Text { get; set; }

        public string? Other { get; set; }

        public bool Bool { get; set; }

        public byte Byte { get; set; }

        public sbyte SByte { get; set; }

        public short Short { get; set; }

        public ushort UShort { get; set; }

        public uint UInt { get; set; }

        public long Long { get; set; }

        public ulong ULong { get; set; }

        public float Float { get; set; }

        public double Double { get; set; }

        public decimal Decimal { get; set; }

        public BigInteger Big { get; set; }

        public char Char { get; set; }

        public Guid Guid { get; set; }

        public DateTime Date { get; set; }

        public DateTimeOffset Offset { get; set; }

        public TimeSpan Span { get; set; }

        public Level Level { get; set; }

        public Rights Rights { get; set; }

        public bool? MaybeBool { get; set; }

        public int? MaybeInt { get; set; }

        public double? MaybeDouble { get; set; }

        public decimal? MaybeDecimal { get; set; }

        public char? MaybeChar { get; set; }

        public Guid? MaybeGuid { get; set; }

        public DateTime? MaybeDate { get; set; }

        public DateTimeOffset? MaybeOffset { get; set; }

        public TimeSpan? MaybeSpan { get; set; }

        public Level? MaybeLevel { get; set; }

        public Place? Place { get; set; }

        public Size Size { get; set; }

        public Size? MaybeSize { get; set; }

        public Spot Spot { get; set; }

        public Spot? MaybeSpot { get; set; }

        public Parcel Parcel { get; set; }

        public Parcel? MaybeParcel { get; set; }

        public Yard Yard { get; set; }

        public Owner? Owner { get; set; }

        public Uri? Link { get; set; }

        public Version? Version { get; set; }

        public IPAddress? Host { get; set; }

        public Rune Rune { get; set; }

        public Rune? MaybeRune { get; set; }

        public BigInteger? MaybeBig { get; set; }

#if NET
        public DateOnly Day { get; set; }

        public TimeOnly Time { get; set; }

        public DateOnly? MaybeDay { get; set; }

        public TimeOnly? MaybeTime { get; set; }

        public Half Half { get; set; }

        public Int128 Int128 { get; set; }

        public UInt128 UInt128 { get; set; }
#endif
    }

    /// <summary>The names in the order they are written: the flattened ones for the object inside.</summary>
    private static readonly string[] Columns = Mapper.WriteAll(new List<Row>(), Csv.ToText()).TrimEnd().Split(',');

    public static TheoryData<int, char, bool, string?> Cases => new()
    {
        { 1, ',', true, null },
        { 2, ';', true, null },
        { 3, '\t', false, null },
        { 4, '|', false, "utf-8" },
        { 5, '-', true, null },
        { 6, '.', true, null },
        { 7, '1', false, null },
        { 8, 'e', true, "utf-8" },
        { 9, ',', true, "utf-16" },
        { 10, ';', false, "utf-16BE" },
        { 11, ':', false, "utf-32" },
    };

    private static CsvOptions Options(char delimiter, bool header, string? encoding)
        => new()
        {
            Delimiter = delimiter,
            HasHeader = header,
            Columns = header ? null : Columns,
            Encoding = encoding is null ? null : Encoding.GetEncoding(encoding),
        };

    [Theory]
    [MemberData(nameof(Cases))]
    public void WhatEveryOutputWritesIsReadBackEqual(int seed, char delimiter, bool header, string? encoding)
    {
        CsvOptions options = Options(delimiter, header, encoding);
        List<Row> rows = Rows(seed);

        byte[]? first = null;

        foreach ((string name, byte[] bytes) in CsvWritingKit.EveryOutput(rows, RowCount, options))
        {
            // The outputs write the same bytes, so what is read back of one is read back of each.
            if (first is null)
            {
                Same(rows, Mapper<Row>.MapAll(Csv.From(new MemoryStream(bytes), options)), name);
                first = bytes;
            }

            Assert.True(first.AsSpan().SequenceEqual(bytes), name);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task WhatIsWrittenToAFileWithoutBlockingIsReadBackEqual(int seed, char delimiter, bool header, string? encoding)
    {
        CsvOptions options = Options(delimiter, header, encoding);
        List<Row> rows = Rows(seed + 100);
        string path = CsvWritingKit.NewPath();

        try
        {
            Assert.Equal(RowCount, await Mapper.WriteAllAsync(CsvWritingKit.Async(rows), Csv.ToFile(path, options)));
            Same(rows, Mapper<Row>.MapAll(Csv.File(path, options)), "ToFile, awaited");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ADateAtEitherEndOfTheCalendarIsReadBackEqual()
    {
        DateTime[] dates = [DateTime.MinValue, DateTime.MaxValue, new(1, 1, 1, 0, 0, 0, DateTimeKind.Utc), DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)];
        DateTimeOffset[] offsets = [DateTimeOffset.MinValue, DateTimeOffset.MaxValue, new(2000, 1, 1, 0, 0, 0, TimeSpan.FromHours(14)), new(2000, 1, 1, 0, 0, 0, TimeSpan.FromHours(-14))];
        List<Row> rows = [.. dates.Zip(offsets, (date, offset) => new Row { Date = date, Offset = offset, Span = date.Kind == DateTimeKind.Utc ? TimeSpan.MinValue : TimeSpan.MaxValue })];
        Same(rows, Mapper<Row>.MapAll(Csv.From(new MemoryStream(Mapper.WriteAll(rows, Csv.ToUtf8())))), "ends");
    }

    // ----- Random rows -----

    private static List<Row> Rows(int seed)
    {
        Random random = new(seed);
        return [.. Enumerable.Range(0, RowCount).Select(i => NewRow(random, i))];
    }

    private static Row NewRow(Random random, int id)
        => new()
        {
            Id = id,
            Text = NewText(random),
            Other = NewText(random),
            Bool = random.Next(2) == 0,
            Byte = (byte)random.Next(256),
            SByte = (sbyte)random.Next(-128, 128),
            Short = (short)Number(random),
            UShort = (ushort)Number(random),
            UInt = (uint)Number(random),
            Long = Number(random),
            ULong = (ulong)Number(random),
            Float = NewFloat(random),
            Double = NewDouble(random),
            Decimal = NewDecimal(random),
            Big = new BigInteger(Number(random)) * Number(random),
            Char = NewChar(random),
            Guid = NewGuid(random),
            Date = NewDate(random),
            Offset = NewOffset(random),
            Span = new TimeSpan(Number(random)),
            Level = (Level)new[] { -1, 5, 1_000, 17 }[random.Next(4)],
            Rights = (Rights)random.Next(8),
            MaybeBool = Maybe(random, random.Next(2) == 0),
            MaybeInt = Maybe(random, (int)Number(random)),
            MaybeDouble = Maybe(random, NewDouble(random)),
            MaybeDecimal = Maybe(random, NewDecimal(random)),
            MaybeChar = Maybe(random, NewChar(random)),
            MaybeGuid = Maybe(random, NewGuid(random)),
            MaybeDate = Maybe(random, NewDate(random)),
            MaybeOffset = Maybe(random, NewOffset(random)),
            MaybeSpan = Maybe(random, new TimeSpan(Number(random))),
            MaybeLevel = Maybe(random, Level.High),

            // An object with nothing in it is read back as none, so one that is there has a value.
            Place = random.Next(3) == 0 ? null : new Place
            {
                City = NewText(random),
                Floor = random.Next(100),
                Position = random.Next(2) == 0 ? null : new Position { North = NewDouble(random), East = NewDouble(random) },
            },
            Size = NewSize(random),
            MaybeSize = Maybe(random, NewSize(random)),
            Spot = NewSpot(random),
            MaybeSpot = Maybe(random, NewSpot(random)),
            Parcel = new Parcel(NewText(random), NewSpot(random), Maybe(random, NewSize(random))),
            MaybeParcel = Maybe(random, new Parcel(NewText(random), NewSpot(random), Maybe(random, NewSize(random)))),
            Yard = new Yard { Number = random.Next(100), Gate = random.Next(2) == 0 ? null : new Gate { Hinge = NewSpot(random), Code = random.Next(100) } },
            Owner = random.Next(3) == 0 ? null : new Owner("Ada " + NewText(random), NewVersion(random)) { Home = Maybe(random, NewSpot(random)) },
            Link = random.Next(3) == 0 ? null : NewUri(random),
            Version = random.Next(3) == 0 ? null : NewVersion(random),
            Host = random.Next(3) == 0 ? null : NewHost(random),
            Rune = NewRune(random),
            MaybeRune = Maybe(random, NewRune(random)),
            MaybeBig = Maybe(random, new BigInteger(Number(random)) * Number(random)),
#if NET
            Day = DateOnly.FromDayNumber(random.Next(DateOnly.MaxValue.DayNumber)),
            Time = new TimeOnly(Math.Abs(Number(random) % TimeSpan.TicksPerDay)),
            MaybeDay = Maybe(random, DateOnly.FromDayNumber(random.Next(DateOnly.MaxValue.DayNumber))),
            MaybeTime = Maybe(random, new TimeOnly(random.Next(24), random.Next(60))),
            Half = BitConverter.UInt16BitsToHalf((ushort)random.Next(0x7C00)),
            Int128 = new Int128((ulong)Number(random), (ulong)Number(random)),
            UInt128 = new UInt128((ulong)Number(random), (ulong)Number(random)),
#endif
        };

    private static Size NewSize(Random random)
        => new() { Width = random.Next(100), Height = random.Next(100), Source = random.Next(2) == 0 ? null : NewUri(random) };

    private static Spot NewSpot(Random random) => new(NewDouble(random), NewDouble(random));

    private static Uri NewUri(Random random)
        => new(new[] { "", "a,b", "../x?y=1;2#z", "http://Example.com", "https://example.com/å b/%41?q=\"1\"", "mailto:a@b.c", "file:///c:/x|y" }[random.Next(7)], UriKind.RelativeOrAbsolute);

    private static Version NewVersion(Random random)
        => random.Next(3) switch
        {
            0 => new(random.Next(100), random.Next(100)),
            1 => new(random.Next(100), random.Next(100), random.Next(100)),
            _ => new(random.Next(100), random.Next(100), random.Next(100), random.Next()),
        };

    private static IPAddress NewHost(Random random)
    {
        byte[] bytes = new byte[random.Next(2) == 0 ? 4 : 16];
        random.NextBytes(bytes);
        return random.Next(4) == 0 ? IPAddress.Loopback : new IPAddress(bytes);
    }

    private static Rune NewRune(Random random) => new(random.Next(2) == 0 ? Characters[random.Next(Characters.Length)] : 0x1F600 + random.Next(50));

    private static T? Maybe<T>(Random random, T value) where T : struct => random.Next(3) == 0 ? null : value;

    /// <summary>A number of any length: as many are short as are long.</summary>
    private static long Number(Random random)
    {
        byte[] bytes = new byte[8];
        random.NextBytes(bytes);
        return BitConverter.ToInt64(bytes, 0) >> random.Next(64);
    }

    private static double NewDouble(Random random)
        => random.Next(6) switch
        {
            0 => random.Next(-1000, 1000) / 100.0,
            1 => new[] { 0.0, -0.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon, double.MaxValue, double.MinValue }[random.Next(8)],
            2 => random.NextDouble(),
            _ => BitConverter.Int64BitsToDouble(Number(random)) is var value && double.IsNaN(value) ? 1e22 : value,
        };

    private static float NewFloat(Random random)
    {
        float value = BitConverter.ToSingle(BitConverter.GetBytes((int)Number(random)), 0);
        return random.Next(4) == 0 ? random.Next(-1000, 1000) / 100f : float.IsNaN(value) ? 1.5f : value;
    }

    private static decimal NewDecimal(Random random)
        => random.Next(3) == 0
            ? random.Next(-10_000_000, 10_000_000) / 100m
            : new decimal((int)Number(random) | 1, (int)Number(random), (int)Number(random), random.Next(2) == 0, (byte)random.Next(29));

    private static Guid NewGuid(Random random)
    {
        byte[] bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    private static DateTime NewDate(Random random)
    {
        // In a third of the dates each: a day alone, whole seconds, every tick.
        long ticks = (long)(random.NextDouble() * DateTime.MaxValue.Ticks);
        ticks -= random.Next(3) switch { 0 => ticks % TimeSpan.TicksPerDay, 1 => ticks % TimeSpan.TicksPerSecond, _ => 0 };

        switch (random.Next(3))
        {
            case 0:
                return new DateTime(ticks);

            case 1:
                return new DateTime(ticks, DateTimeKind.Utc);

            default:
                // Local time where every machine's zone has whole minutes, and only times the clock has shown.
                DateTime local = new(new DateTime(1980, 1, 1).Ticks + (ticks % (50 * 365 * TimeSpan.TicksPerDay)), DateTimeKind.Local);
                return TimeZoneInfo.Local.IsInvalidTime(local) ? local.Date.AddHours(12) : local;
        }
    }

    private static DateTimeOffset NewOffset(Random random)
        => new(new DateTime(2000, 1, 1).AddTicks(Number(random) % (1_000 * TimeSpan.TicksPerDay)), TimeSpan.FromMinutes(random.Next(-14 * 60, (14 * 60) + 1)));

    private static readonly string[] Pieces =
        [",", ";", "\t", "|", "\"", "\"\"", "\r", "\n", "\r\n", " ", "a", "Bergen", "æøå", "€", "\U0001F600", "日本", "=1+1", "\0", "\uFEFF", "0", "-", ".", "e", "'"];

    private static string? NewText(Random random)
        => random.Next(8) switch
        {
            0 => null,
            1 => "",
            2 => "plain text " + random.Next(1000),
            3 when random.Next(50) == 0 => new string('x', random.Next(40_000)) + "\"",
            _ => string.Concat(Enumerable.Range(0, random.Next(1, 12)).Select(_ => Pieces[random.Next(Pieces.Length)])),
        };

    private const string Characters = ",;\t|\"\r\n abcø€.-1:e\0";

    private static char NewChar(Random random) => Characters[random.Next(Characters.Length)];

    // ----- Comparison -----

    private static void Same(List<Row> expected, List<Row> actual, string output)
    {
        Assert.Equal(expected.Count, actual.Count);

        for (int i = 0; i < expected.Count; i++)
        {
            Same(expected[i], actual[i], $"{output}, row {i}");
        }
    }

    private static void Same(object? expected, object? actual, string path)
    {
        if (expected is Row or Place or Position or Size or Spot or Parcel or Yard or Gate or Owner && actual is not null)
        {
            if (expected is Size size)
            {
                Same(size.Height, ((Size)actual).Height, $"{path}, Height");
            }

            foreach (PropertyInfo property in expected.GetType().GetProperties())
            {
                Same(property.GetValue(expected), property.GetValue(actual), $"{path}, {property.Name}");
            }

            return;
        }

        // As exact as the type can say: the sign of a zero, the zeros of a decimal, the kind of a date and the offset of a moment.
        if (!Equals(Exact(expected), Exact(actual)))
        {
            Assert.Fail($"{path}: '{expected}' was read back as '{actual}'.");
        }
    }

    private static object? Exact(object? value)
        => value switch
        {
            double number => BitConverter.DoubleToInt64Bits(number),
            float number => BitConverter.ToInt32(BitConverter.GetBytes(number), 0),
            decimal number => string.Join(" ", decimal.GetBits(number)),
            DateTime date => (date.Ticks, date.Kind),
            DateTimeOffset moment => (moment.Ticks, moment.Offset),
            Uri uri => (uri.OriginalString, uri.IsAbsoluteUri),
            _ => value,
        };
}
