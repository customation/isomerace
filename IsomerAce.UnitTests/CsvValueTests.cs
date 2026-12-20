using IsomerAce.Data;
using System.Globalization;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>
/// The typed getters of the CSV reader against the general .NET parsers, and
/// rows mapped onto objects: types, options, encodings, closing.
/// </summary>
public sealed class CsvValueTests
{
    public enum Level
    {
        Low = 1,
        High = 2,
    }

    private delegate bool TryParse<T>(string text, out T value);

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

    private static MemoryStream Stream(string text) => new(Bytes(text));

    /// <summary>A reader on a one-column file whose one row holds this text in quotes, so any text can be given; on the row.</summary>
    private static CsvReader One(string field)
    {
        CsvReader reader = Csv.From(Stream("V\n\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"\n")).Open();
        Assert.True(reader.Read());
        return reader;
    }

    private static string Trimmed(string field) => field.Trim(' ', '\t');

    /// <summary>
    /// The getter must give what the general parser gives for the trimmed text,
    /// or throw a FormatException that names line 2 and column V when the
    /// general parser refuses. <see cref="CsvReader.GetFieldValue{T}"/> must agree.
    /// </summary>
    private static void Agrees<T>(string field, Func<CsvReader, T> getter, TryParse<T> general, Func<T, T, bool> same, string typeName)
    {
        bool parses = general(Trimmed(field), out T expected);
        using CsvReader reader = One(field);

        if (parses)
        {
            T actual = getter(reader);
            Assert.True(same(expected, actual), $"{typeName} \"{Escape(field)}\": expected {Format(expected)} but got {Format(actual)}");
            T generic = reader.GetFieldValue<T>(0);
            Assert.True(same(expected, generic), $"{typeName} \"{Escape(field)}\": GetFieldValue gave {Format(generic)}, expected {Format(expected)}");
        }
        else
        {
            FormatException error = Assert.Throws<FormatException>(() => getter(reader));
            Assert.Contains("Line 2", error.Message);
            Assert.Contains("column 'V'", error.Message);
            Assert.Contains("is not a valid " + typeName, error.Message);
            Assert.Throws<FormatException>(() => reader.GetFieldValue<T>(0));
        }
    }

    private static string Format<T>(T value) => value switch
    {
        DateTime date => $"{date.Ticks} {date.Kind}",
        DateTimeOffset date => $"{date.Ticks} {date.Offset}",
        decimal number => number.ToString(Invariant) + " bits " + string.Join(",", decimal.GetBits(number)),
        double number => BitConverter.DoubleToInt64Bits(number).ToString("X", Invariant),
        float number => BitConverter.SingleToInt32Bits(number).ToString("X", Invariant),
        _ => Convert.ToString(value, Invariant) ?? "null",
    };

    private static string Escape(string text) => text.Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);

    // ----- Dates -----

#if !NETFRAMEWORK
    private static bool GeneralDateTime(string text, out DateTime value)
        => DateTime.TryParse(text, Invariant, DateTimeStyles.RoundtripKind, out value);
#else
    // .NET Framework throws for a fraction that rounds up past 9999-12-31; .NET reports a failure.
    private static bool GeneralDateTime(string text, out DateTime value)
    {
        try
        {
            return DateTime.TryParse(text, Invariant, DateTimeStyles.RoundtripKind, out value);
        }
        catch (ArgumentOutOfRangeException)
        {
            value = default;
            return false;
        }
    }
#endif

    private static bool SameDateTime(DateTime a, DateTime b) => a.Ticks == b.Ticks && a.Kind == b.Kind;

#if !NETFRAMEWORK
    private static bool GeneralOffset(string text, out DateTimeOffset value)
        => DateTimeOffset.TryParse(text, Invariant, DateTimeStyles.AssumeUniversal, out value);
#else
    private static bool GeneralOffset(string text, out DateTimeOffset value)
    {
        try
        {
            return DateTimeOffset.TryParse(text, Invariant, DateTimeStyles.AssumeUniversal, out value);
        }
        catch (ArgumentOutOfRangeException)
        {
            value = default;
            return false;
        }
    }
#endif

    private static bool SameOffset(DateTimeOffset a, DateTimeOffset b) => a.Ticks == b.Ticks && a.Offset == b.Offset;

    private static readonly string[] DateTexts =
    [
        "2026-01-02", "2026-01-02T03:04", "2026-01-02 03:04", "2026-01-02T03:04:05", "2026-01-02 03:04:05",
        "2026-01-02T03:04:05.1", "2026-01-02T03:04:05.12", "2026-01-02T03:04:05.123", "2026-01-02T03:04:05.1234",
        "2026-01-02T03:04:05.12345", "2026-01-02T03:04:05.123456", "2026-01-02T03:04:05.1234567",
        "2026-01-02T03:04:05.12345678", "2026-01-02T03:04:05.123456789", "2026-01-02T03:04:05.99999999",
        "2026-01-02T03:04:05.9999999", "2026-01-02T03:04:05.00000009", "2026-01-02T03:04:05.",
        "2026-01-02T03:04:05.1234567890123456789012345678901234567890123456789012345678901234567890",
        "2026-01-02T03:04Z", "2026-01-02T03:04:05Z", "2026-01-02T03:04:05.5Z", "2026-01-02T03:04:05.1234567Z",
        "2026-01-02T03:04:05z", "2026-01-02t03:04:05", "2026-01-02t03:04:05Z", "2026-01-02 03:04:05Z",
        "2026-01-02T03:04:05+01:00", "2026-01-02T03:04:05-05:30", "2026-01-02T03:04:05+14:00", "2026-01-02T03:04:05-14:00",
        "2026-01-02T03:04:05+14:01", "2026-01-02T03:04:05+15:00", "2026-01-02T03:04:05+00:00", "2026-01-02T03:04:05-00:00",
        "2026-01-02T03:04:05+01:60", "2026-01-02T03:04:05+0100", "2026-01-02T03:04:05+01", "2026-01-02T03:04:05 +01:00",
        "2026-01-02T03:04:05 Z", "2026-01-02T03:04+01:00", "2026-01-02T03:04:05.5+01:00", "2026-01-02+01:00", "2026-01-02Z",
        "0001-01-01", "0001-01-01T00:00:00", "0001-01-01T00:00:00Z", "0001-01-01T00:00:00+01:00", "0001-01-01T00:00:00-01:00",
        "0001-01-01T00:00:00.0000001", "0001-01-01T01:00:00+01:00", "0001-01-01T14:00:00+14:00", "0001-01-01T13:59:59+14:00",
        "9999-12-31", "9999-12-31T23:59:59", "9999-12-31T23:59:59.9999999", "9999-12-31T23:59:59.9999999Z",
        "9999-12-31T23:59:59.99999999", "9999-12-31T23:59:59+00:00", "9999-12-31T23:59:59-01:00", "9999-12-31T23:59:59+01:00",
        "9999-12-31T10:00:00-14:00", "9999-12-31T09:59:59.9999999-14:00",
        "2024-02-29", "2023-02-29", "1900-02-29", "2000-02-29", "2100-02-29", "2024-02-30", "2026-04-31", "2026-04-30",
        "2026-01-02T24:00:00", "2026-01-02T24:00", "2026-01-02T23:59:60", "2026-01-02T23:60:00", "2026-01-02T23:59:59",
        "2026-13-01", "2026-00-10", "2026-01-00", "2026-01-32", "0000-01-01", "0000-12-31", "10000-01-01", "-2026-01-02",
        "2026-1-2", "2026-01-2", "2026-1-02", "20260102", "2026/01/02", "01/02/2026", "2026-01-02T03", "2026-01-02T3:04",
        "2026-01-02T03:4", "2026-01-02T03:04:5", "2026-01-02 T03:04", "2026-01-02  03:04", "2026-01-02T03:04:05,5",
        "2026-01-02TT03:04", "2026-01-02T03:04:", "2026-01-02T03:04:05:06", "2026-01-02T03:04:05Zx", "2026-01-02x",
        " 2026-01-02 ", "\t2026-01-02T03:04:05Z\t", "2026-01-02T03:04:05 ", "", " ", "x", "2026", "2026-01", "2026-01-0",
        "2026-01-02T", "2026-01-02 ", "Jan 2 2026", "2026-01-02T03:04:05.1.2", "2026-01-02T03:04:05..1", "2026-W01-5",
        "２０２６-01-02", "2026-01-02T03:04:05+01:00:00", "2026-01-02T03:04:05+1:00", "2026-01-02T03:04:05Z+01:00",
    ];

    [Fact]
    public void DateTimesAgreeWithTheGeneralParserOnKnownTexts()
    {
        foreach (string text in DateTexts)
        {
            Agrees(text, reader => reader.GetDateTime(0), GeneralDateTime, SameDateTime, "DateTime");
        }
    }

    [Fact]
    public void DateTimeOffsetsAgreeWithTheGeneralParserOnKnownTexts()
    {
        foreach (string text in DateTexts)
        {
            Agrees(text, reader => reader.GetFieldValue<DateTimeOffset>(0), GeneralOffset, SameOffset, "DateTimeOffset");
        }
    }

#if NET8_0_OR_GREATER
    [Fact]
    public void DateOnlysAgreeWithTheGeneralParserOnKnownTexts()
    {
        foreach (string text in DateTexts)
        {
            Agrees(text, reader => reader.GetFieldValue<DateOnly>(0),
                (string s, out DateOnly v) => DateOnly.TryParse(s, Invariant, DateTimeStyles.None, out v),
                (a, b) => a == b, "DateOnly");
        }
    }
#endif

    /// <summary>A date text in one of the ISO forms, or near one: right most of the time, wrong in one place now and then.</summary>
    private static string RandomDateText(Random random)
    {
        int[] years = [1, 2, 99, 100, 400, 1900, 1999, 2000, 2024, 2026, 2100, 9998, 9999, 0];
        int year = random.Next(3) == 0 ? years[random.Next(years.Length)] : random.Next(1, 10000);
        int month = random.Next(40) == 0 ? random.Next(0, 14) : random.Next(1, 13);
        int day = random.Next(40) == 0 ? random.Next(0, 33) : random.Next(1, 29);
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"{year:D4}-{month:D2}-{day:D2}");

        if (random.Next(4) == 0)
        {
            return text.ToString();
        }

        text.Append(random.Next(10) switch { 0 => ' ', 1 => 't', _ => 'T' });
        int hour = random.Next(40) == 0 ? random.Next(24, 26) : random.Next(0, 24);
        int minute = random.Next(40) == 0 ? random.Next(60, 62) : random.Next(0, 60);
        text.Append(CultureInfo.InvariantCulture, $"{hour:D2}:{minute:D2}");

        if (random.Next(5) != 0)
        {
            int second = random.Next(40) == 0 ? random.Next(60, 62) : random.Next(0, 60);
            text.Append(CultureInfo.InvariantCulture, $":{second:D2}");

            if (random.Next(2) == 0)
            {
                text.Append('.');
                int digits = random.Next(0, 10);
                for (int i = 0; i < digits; i++)
                {
                    text.Append((char)('0' + random.Next(10)));
                }
            }
        }

        switch (random.Next(8))
        {
            case 0:
            case 1:
            case 2:
                text.Append('Z');
                break;
            case 3:
            case 4:
                int hours = random.Next(20) == 0 ? random.Next(14, 17) : random.Next(0, 14);
                int minutes = random.Next(20) == 0 ? random.Next(60, 62) : random.Next(0, 60);
                text.Append(CultureInfo.InvariantCulture, $"{(random.Next(2) == 0 ? '+' : '-')}{hours:D2}:{minutes:D2}");
                break;
            case 5:
                text.Append(random.Next(2) == 0 ? "z" : "+0100");
                break;
        }

        return text.ToString();
    }

    [Fact]
    public void RandomIsoTextsAgreeWithTheGeneralParsers()
    {
        Random random = new(20261216);

        for (int i = 0; i < 12000; i++)
        {
            string text = RandomDateText(random);
            Agrees(text, reader => reader.GetDateTime(0), GeneralDateTime, SameDateTime, "DateTime");
            Agrees(text, reader => reader.GetFieldValue<DateTimeOffset>(0), GeneralOffset, SameOffset, "DateTimeOffset");
#if NET8_0_OR_GREATER
            Agrees(text, reader => reader.GetFieldValue<DateOnly>(0),
                (string s, out DateOnly v) => DateOnly.TryParse(s, Invariant, DateTimeStyles.None, out v),
                (a, b) => a == b, "DateOnly");
#endif
        }
    }

    [Fact]
    public void TheFastDatePathKeepsTicksAndKind()
    {
        using (CsvReader reader = One("2026-01-02T03:04:05.1234567Z"))
        {
            DateTime value = reader.GetDateTime(0);
            Assert.Equal(DateTimeKind.Utc, value.Kind);
            Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks + 1234567, value.Ticks);
        }

        using (CsvReader reader = One("2026-01-02T03:04:05"))
        {
            Assert.Equal(DateTimeKind.Unspecified, reader.GetDateTime(0).Kind);
        }

        using (CsvReader reader = One("2026-01-02T03:04:05+02:00"))
        {
            DateTime value = reader.GetDateTime(0);
            Assert.Equal(DateTimeKind.Local, value.Kind);
            Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)).UtcDateTime, value.ToUniversalTime());
        }
    }

    [Fact]
    public void ADateTimeOffsetWithoutAnOffsetIsUtc()
    {
        using CsvReader reader = One("2026-01-02T03:04:05");

        DateTimeOffset value = reader.GetFieldValue<DateTimeOffset>(0);

        Assert.Equal(TimeSpan.Zero, value.Offset);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5).Ticks, value.Ticks);
    }

    [Fact]
    public void TimesAndSpansAgreeWithTheGeneralParsers()
    {
        string[] times =
        [
            "03:04", "03:04:05", "03:04:05.1234567", "03:04:05.12345678", "24:00", "24:00:00", "12:00 AM", "12:00 PM", "3:04 pm",
            "00:00", "23:59:59.9999999", "23:60", "T03:04", "", " 03:04 ", "3", "03:04:05.", "03:04:5", "1.02:03:04", "-03:04",
        ];

        foreach (string text in times)
        {
#if NET8_0_OR_GREATER
            Agrees(text, reader => reader.GetFieldValue<TimeOnly>(0),
                (string s, out TimeOnly v) => TimeOnly.TryParse(s, Invariant, DateTimeStyles.None, out v), (a, b) => a == b, "TimeOnly");
#endif
        }

        string[] spans =
        [
            "00:00:01", "1.02:03:04", "-1.02:03:04.5", "24:00:00", "1:2:3", "12", "1.5", "00:00:00.1234567", "00:00:00.12345678",
            "10675199.02:48:05.4775807", "10675199.02:48:05.4775808", "-10675199.02:48:05.4775808", "abc", " 1:00:00 ", "", "+1:00:00",
            "1:00:00:00", "0:0:0", "00:00:60", "00:60:00", "1,02:03:04",
        ];

        foreach (string text in spans)
        {
            Agrees(text, reader => reader.GetFieldValue<TimeSpan>(0),
                (string s, out TimeSpan v) => TimeSpan.TryParse(s, Invariant, out v), (a, b) => a == b, "TimeSpan");
        }
    }

    // ----- Numbers -----

    private static readonly string[] DecimalTexts =
    [
        "0", "0.0", "0.00", "0.000", "-0", "-0.0", "+0", "+0.00", "00", "0.", ".0", "-.0", "1", "-1", "+1", "1.50", "1.5", "1.500000", "-1.50",
        "1.", ".5", "-.5", "+.5", "+1.5", "00.50", "0.5", "0001", "000.100", "10", "100", "100.00", "1000000", "123456789012345678",
        "1234567890123456789", "-123456789012345678", "-1234567890123456789", "12345678901234567.8", "123456789012345678.9", "1234567890123456789.0",
        "0.123456789012345678", "0.1234567890123456789", "0.000000000000000001", "0.0000000000000000001", "123456789.123456789012345678",
        "1234567890123456789012345678", "12345678901234567890123456789", "79228162514264337593543950335", "79228162514264337593543950336",
        "-79228162514264337593543950335", "-79228162514264337593543950336", "7922816251426433759354395033.5", "7922816251426433759354395033.6",
        "0.0000000000000000000000000001", "0.00000000000000000000000000001", "0.00000000000000000000000000005", "0.00000000000000000000000000015",
        "1.0000000000000000000000000000", "1.00000000000000000000000000000", "1.000000000000000000000000000000",
        "0.0000000000000000000000000000", "0.00000000000000000000000000000", "-0.0000000000000000000000000000",
        "1e5", "1E5", "1e-5", "1E-5", "1.5e3", "1.50e3", "1.5e-3", "1e+2", "1e", "1e+", "e5", "1e5.5", "0e0", "0e5", "-0e0", "1e28", "1e29",
        "1e-28", "1e-29", "7.9228162514264337593543950335e28", "1.5E+2", "123456789012345678e1", "0.00e2", "10e-1", "100e-2",
        " 1.5 ", "\t1.5", "1.5\t", "  -2  ", "1 .5", "1. 5", "1 5", "--1", "+-1", "-+1", "1-", "1,5", "1,000", "1_000", "1.2.3", "..5",
        "", " ", ".", "-", "+", "-.", "+.", "NaN", "Infinity", "0x10", "1f", "1d", "1m", "$1", "1%", "(1)", "１２", "٣", "1 ", "１.５",
    ];

    private static bool GeneralDecimal(string text, out decimal value)
        => decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, Invariant, out value);

    private static bool SameDecimal(decimal a, decimal b) => decimal.GetBits(a).SequenceEqual(decimal.GetBits(b));

    [Fact]
    public void DecimalsAgreeWithTheGeneralParserInValueAndScale()
    {
        foreach (string text in DecimalTexts)
        {
            Agrees(text, reader => reader.GetDecimal(0), GeneralDecimal, SameDecimal, "Decimal");
        }
    }

    [Fact]
    public void RandomDecimalTextsAgreeWithTheGeneralParserInValueAndScale()
    {
        Random random = new(1216);

        for (int i = 0; i < 30000; i++)
        {
            StringBuilder text = new();

            if (random.Next(3) == 0)
            {
                text.Append(random.Next(2) == 0 ? '-' : '+');
            }

            int whole = random.Next(5) == 0 ? random.Next(15, 32) : random.Next(0, 8);
            for (int d = 0; d < whole; d++)
            {
                text.Append(random.Next(8) == 0 ? '0' : (char)('0' + random.Next(10)));
            }

            if (random.Next(2) == 0)
            {
                text.Append('.');
                int fraction = random.Next(5) == 0 ? random.Next(15, 32) : random.Next(0, 6);
                for (int d = 0; d < fraction; d++)
                {
                    text.Append(random.Next(3) == 0 ? '0' : (char)('0' + random.Next(10)));
                }
            }

            if (random.Next(10) == 0)
            {
                text.Append(random.Next(2) == 0 ? 'e' : 'E').Append(random.Next(3) == 0 ? "-" : "").Append(random.Next(0, 32));
            }

            if (random.Next(15) == 0)
            {
                text.Insert(0, ' ');
                text.Append('\t');
            }

            Agrees(text.ToString(), reader => reader.GetDecimal(0), GeneralDecimal, SameDecimal, "Decimal");
        }
    }

    private static readonly string[] IntegerTexts =
    [
        "0", "-0", "+0", "1", "-1", "+1", "127", "128", "-128", "-129", "255", "256", "-1", "32767", "32768", "-32768", "-32769", "65535", "65536",
        "2147483647", "2147483648", "-2147483648", "-2147483649", "4294967295", "4294967296", "9223372036854775807", "9223372036854775808",
        "-9223372036854775808", "-9223372036854775809", "18446744073709551615", "18446744073709551616", "99999999999999999999999999999",
        "", " ", "+", "-", "1 ", "  7  ", "\t7", "7\t", "1_000", "1,000", "1.0", "1.", ".1", "1e3", "0x10", "00007", "000000000000000000000001",
        "+-1", "--1", "- 1", "1-", "٣", "００７", "١٢", "1 ", "NaN",
    ];

    private static void IntegerAgrees<T>(string text, Func<CsvReader, T> getter, TryParse<T> general, string typeName)
        => Agrees(text, getter, general, (a, b) => EqualityComparer<T>.Default.Equals(a, b), typeName);

    [Fact]
    public void IntegersAgreeWithTheGeneralParserAtTheirLimitsAndBeyond()
    {
        foreach (string text in IntegerTexts)
        {
            IntegerAgrees(text, reader => reader.GetByte(0),
                (string s, out byte v) => byte.TryParse(s, NumberStyles.AllowLeadingSign, Invariant, out v), "Byte");
            IntegerAgrees(text, reader => reader.GetInt16(0),
                (string s, out short v) => short.TryParse(s, NumberStyles.AllowLeadingSign, Invariant, out v), "Int16");
            IntegerAgrees(text, reader => reader.GetInt32(0),
                (string s, out int v) => int.TryParse(s, NumberStyles.AllowLeadingSign, Invariant, out v), "Int32");
            IntegerAgrees(text, reader => reader.GetInt64(0),
                (string s, out long v) => long.TryParse(s, NumberStyles.AllowLeadingSign, Invariant, out v), "Int64");
        }
    }

    [Fact]
    public void OneBeyondTheLimitIsAFormatExceptionThatNamesTheLineAndColumn()
    {
        using CsvReader reader = Csv.From(Stream("A,B\n1,2147483648\n")).Open();
        Assert.True(reader.Read());

        FormatException error = Assert.Throws<FormatException>(() => reader.GetInt32(1));

        Assert.Equal("Line 2, column 'B': '2147483648' is not a valid Int32.", error.Message);
    }

    [Fact]
    public void ALongTextIsCutInTheMessage()
    {
        using CsvReader reader = One(new string('9', 200));

        FormatException error = Assert.Throws<FormatException>(() => reader.GetInt32(0));

        Assert.Contains(new string('9', 50) + "...", error.Message);
        Assert.DoesNotContain(new string('9', 51), error.Message);
    }

    private static readonly string[] FloatTexts =
    [
        "0", "-0", "+0", "1", "1.5", "-1.5", ".5", "5.", "1e10", "1E10", "1e-5", "+.5e-3", "1e308", "1.7976931348623157e308", "1.7976931348623159e308",
        "1e309", "-1e309", "1e-324", "4.9e-324", "2e-324", "1e-400", "3.4028235e38", "3.4028236e38", "3.5e38", "1e39", "1.4e-45", "7e-46",
        "NaN", "nan", "NAN", "-NaN", "Infinity", "-Infinity", "+Infinity", "infinity", "INFINITY", "Inf", "∞", "-∞", "1.5.2", "1,5", "1e", "e1",
        " 3.25 ", "\t3.25\t", "1.5f", "1.5d", "0x1p3", "", " ", ".", "-", "+", "1 000", "1e+", "1e+5", "1E-05", "123456789012345678901234567890",
        "0.1", "0.2", "0.30000000000000004", "16777217", "9007199254740993", "٣", "1e1000000000", "1e-1000000000",
    ];

#if !NETFRAMEWORK
    private static bool GeneralDouble(string text, out double value) => double.TryParse(text, NumberStyles.Float, Invariant, out value);

    private static bool GeneralSingle(string text, out float value) => float.TryParse(text, NumberStyles.Float, Invariant, out value);
#else
    // On .NET Framework the reference is the framework's own parser, because the text of a float or double follows
    // the runtime there. The library gives the same value as .NET 8 for what the framework parser gets wrong in
    // plain sight: it reports a number too large for the type as a failure, reads "-0" as zero, and knows NaN and
    // Infinity only in one spelling. So the reference is made to give infinity, a negative zero and the symbols
    // that .NET 8 reads.
    private static readonly HashSet<string> Symbols = new(StringComparer.OrdinalIgnoreCase)
    {
        "NaN", "+NaN", "-NaN", "Infinity", "+Infinity", "-Infinity",
    };

    private static bool GeneralDouble(string text, out double value)
    {
        try
        {
            value = double.Parse(text, NumberStyles.Float, Invariant);
            if (value == 0 && text.StartsWith("-", StringComparison.Ordinal))
            {
                value = -0.0;
            }

            return true;
        }
        catch (OverflowException)
        {
            value = text.StartsWith("-", StringComparison.Ordinal) ? double.NegativeInfinity : double.PositiveInfinity;
            return true;
        }
        catch (FormatException)
        {
            value = text.Equals("-Infinity", StringComparison.OrdinalIgnoreCase) ? double.NegativeInfinity
                : text.EndsWith("Infinity", StringComparison.OrdinalIgnoreCase) ? double.PositiveInfinity : double.NaN;
            return Symbols.Contains(text);
        }
    }

    private static bool GeneralSingle(string text, out float value)
    {
        try
        {
            value = float.Parse(text, NumberStyles.Float, Invariant);
            if (value == 0 && text.StartsWith("-", StringComparison.Ordinal))
            {
                value = -0.0f;
            }

            return true;
        }
        catch (OverflowException)
        {
            value = text.StartsWith("-", StringComparison.Ordinal) ? float.NegativeInfinity : float.PositiveInfinity;
            return true;
        }
        catch (FormatException)
        {
            value = text.Equals("-Infinity", StringComparison.OrdinalIgnoreCase) ? float.NegativeInfinity
                : text.EndsWith("Infinity", StringComparison.OrdinalIgnoreCase) ? float.PositiveInfinity : float.NaN;
            return Symbols.Contains(text);
        }
    }
#endif

    [Fact]
    public void DoublesAndFloatsAgreeWithTheGeneralParser()
    {
        foreach (string text in FloatTexts)
        {
            Agrees(text, reader => reader.GetDouble(0),
                (string s, out double v) => GeneralDouble(s, out v),
                (a, b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b) || (double.IsNaN(a) && double.IsNaN(b)), "Double");
            Agrees(text, reader => reader.GetFloat(0),
                (string s, out float v) => GeneralSingle(s, out v),
                (a, b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b) || (float.IsNaN(a) && float.IsNaN(b)), "Single");
        }
    }

    // ----- Other types -----

    [Fact]
    public void BooleansTakeTrueFalseInAnyCaseAndOneZero()
    {
        string[] texts =
        [
            "true", "TRUE", "True", "tRuE", "false", "FALSE", "False", "fAlSe", "1", "0", "01", "00", "2", "-1", "t", "f", "yes", "no", "y", "n", "",
            " true ", "\ttrue", "false\t", "truee", "tru", "１", "True\n", " 1 ", " 0 ", "+1", "1.0", "true false", "TRUE ", "ｔｒｕｅ",
        ];

        foreach (string text in texts)
        {
            string trimmed = Trimmed(text);
            bool? expected = trimmed == "1" ? true
                : trimmed == "0" ? false
                : string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ? true
                : string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ? false
                : null;

            Agrees(text, reader => reader.GetBoolean(0),
                (string s, out bool v) =>
                {
                    v = expected == true;
                    return expected.HasValue;
                },
                (a, b) => a == b, "Boolean");
        }
    }

    [Fact]
    public void GuidsAreTakenInEveryFormatTheGeneralParserTakes()
    {
        Guid guid = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");
        string[] texts =
        [
            guid.ToString("D"), guid.ToString("N"), guid.ToString("B"), guid.ToString("P"), guid.ToString("X"),
            guid.ToString("D").ToUpperInvariant(), guid.ToString("N").ToUpperInvariant(), guid.ToString("B").ToUpperInvariant(),
            guid.ToString("X").ToUpperInvariant(), "  " + guid + "  ", "\t" + guid, Guid.Empty.ToString("D"), Guid.Empty.ToString("N"),
            "7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c1", "7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c111", "7b0e4f0a7d5f-4b53-9a0c-6b6f6b1d2c11",
            "{7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11", "7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11}", "(7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11}",
            "g b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11", "", " ", "x", "0", "ＧＵＩＤ",
        ];

        foreach (string text in texts)
        {
            Agrees(text, reader => reader.GetGuid(0), (string s, out Guid v) => Guid.TryParse(s, out v), (a, b) => a == b, "Guid");
        }
    }

    [Fact]
    public void ACharIsOneCharacterAndSpacesAreNotRemoved()
    {
        foreach (string text in new[] { "a", "é", "日", " ", "\t", "\"" })
        {
            using CsvReader reader = One(text);
            Assert.Equal(text[0], reader.GetChar(0));
        }

        foreach (string text in new[] { "", "ab", "😀", " a", "é " })
        {
            using CsvReader reader = One(text);
            Assert.Throws<FormatException>(() => reader.GetChar(0));
        }
    }

    [Fact]
    public void ANullFieldThrowsInvalidCastFromEveryTypedGetterAndGivesDBNullFromGetValue()
    {
        using CsvReader reader = Csv.From(Stream("A,B\n,x\n")).Open();
        Assert.True(reader.Read());

        Assert.True(reader.IsDBNull(0));
        Assert.Equal(DBNull.Value, reader.GetValue(0));
        Assert.Equal(DBNull.Value, reader[0]);
        Assert.Equal(DBNull.Value, reader["A"]);
        Assert.Throws<InvalidCastException>(() => reader.GetBoolean(0));
        Assert.Throws<InvalidCastException>(() => reader.GetByte(0));
        Assert.Throws<InvalidCastException>(() => reader.GetInt16(0));
        Assert.Throws<InvalidCastException>(() => reader.GetInt32(0));
        Assert.Throws<InvalidCastException>(() => reader.GetInt64(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFloat(0));
        Assert.Throws<InvalidCastException>(() => reader.GetDouble(0));
        Assert.Throws<InvalidCastException>(() => reader.GetDecimal(0));
        Assert.Throws<InvalidCastException>(() => reader.GetDateTime(0));
        Assert.Throws<InvalidCastException>(() => reader.GetGuid(0));
        Assert.Throws<InvalidCastException>(() => reader.GetChar(0));
        Assert.Throws<InvalidCastException>(() => reader.GetString(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<int>(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<DateTimeOffset>(0));
#if NET8_0_OR_GREATER
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<DateOnly>(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<TimeOnly>(0));
#endif
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<TimeSpan>(0));
        Assert.Equal(DBNull.Value, reader.GetFieldValue<object>(0));
    }

    [Fact]
    public void AQuotedEmptyFieldIsAnEmptyStringAndNotNullForTypedGetters()
    {
        using CsvReader reader = One("");

        Assert.False(reader.IsDBNull(0));
        Assert.Equal("", reader.GetString(0));
        Assert.Equal("", reader.GetValue(0));
        Assert.Throws<FormatException>(() => reader.GetInt32(0));
    }

    [Fact]
    public void GetFieldValueRefusesATypeItCannotParse()
    {
        using CsvReader reader = One("1");

        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<Uri>(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<int?>(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<Level>(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<byte[]>(0));
        Assert.Equal("1", reader.GetFieldValue<string>(0));
        Assert.Equal("1", reader.GetFieldValue<object>(0));
    }

    [Fact]
    public void BinaryAndPartialReadsAreNotSupported()
    {
        using CsvReader reader = One("abc");

        Assert.Throws<NotSupportedException>(() => reader.GetBytes(0, 0, null, 0, 0));
        Assert.Throws<NotSupportedException>(() => reader.GetChars(0, 0, null, 0, 0));
    }

    [Fact]
    public void StringsKeepTheirSpacesDoubledQuotesAndNonAsciiCharacters()
    {
        string huge = new string('x', 300_000) + "\"" + new string('é', 100_000);
        string[] texts =
        [
            " a ", "\ta\t", "say \"hi\"", "\"\"", "\"", "a,b", "a\nb", "a\r\nb", "a\rb", "Æble", "日本語", "😀", "é", "\0", "x y", huge,
        ];

        foreach (string text in texts)
        {
            using CsvReader reader = One(text);
            Assert.Equal(text, reader.GetString(0));
            Assert.Equal(text, reader.GetValue(0));
            Assert.Equal(text, reader.GetFieldValue<string>(0));
        }
    }

    [Fact]
    public void AnUnquotedFieldKeepsItsSpacesAndAQuoteInTheMiddle()
    {
        using CsvReader reader = Csv.From(Stream("A,B,C\n a b ,x\"y,\"z\"\"\"\n")).Open();
        Assert.True(reader.Read());

        Assert.Equal(" a b ", reader.GetString(0));
        Assert.Equal("x\"y", reader.GetString(1));
        Assert.Equal("z\"", reader.GetString(2));
    }

    [Fact]
    public void AnUnquotedFieldMayEndInAQuoteAndAnEmptyQuotedFieldMayBeLast()
    {
        List<string?[]> rows = [];
        using (CsvReader reader = Csv.From(Stream("A,B\nab\",\"\"\nc,\"\"")).Open())
        {
            while (reader.Read())
            {
                rows.Add([reader.GetString(0), reader.GetString(1)]);
            }
        }

        Assert.Equal(2, rows.Count);
        Assert.Equal("ab\"", rows[0][0]);
        Assert.Equal("", rows[0][1]);
        Assert.Equal("", rows[1][1]);
    }

    // ----- The reader as a DbDataReader -----

    [Fact]
    public void TheReaderAnswersTheDbDataReaderQuestions()
    {
        using CsvReader reader = Csv.From(Stream("Id,Name,id\n1,a,2\n3,b,4\n")).Open();

        Assert.Equal(3, reader.FieldCount);
        Assert.Equal(3, reader.VisibleFieldCount);
        Assert.Equal(0, reader.Depth);
        Assert.Equal(-1, reader.RecordsAffected);
        Assert.False(reader.IsClosed);
        Assert.True(reader.HasRows);
        Assert.Equal(0, reader.GetOrdinal("Id"));
        Assert.Equal(2, reader.GetOrdinal("id"));
        Assert.Equal(1, reader.GetOrdinal("NAME"));
        Assert.Throws<IndexOutOfRangeException>(() => reader.GetOrdinal("missing"));
        Assert.Equal(typeof(string), reader.GetFieldType(2));
        Assert.Equal("text", reader.GetDataTypeName(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetFieldType(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.GetFieldType(-1));
        Assert.Throws<InvalidOperationException>(() => reader.GetString(0));
        Assert.True(reader.Read());
        Assert.Equal(2, reader.Line);
        Assert.Throws<IndexOutOfRangeException>(() => reader.GetString(3));
        Assert.Throws<IndexOutOfRangeException>(() => reader.GetString(-1));
        object[] two = new object[2];
        Assert.Equal(2, reader.GetValues(two));
        Assert.Equal(["1", "a"], two);
        object[] five = new object[5];
        Assert.Equal(3, reader.GetValues(five));
        Assert.True(reader.Read());
        Assert.Equal(3, reader.Line);
        Assert.False(reader.Read());
        Assert.False(reader.Read());
        Assert.False(reader.NextResult());
        Assert.Throws<InvalidOperationException>(() => reader.GetString(0));
    }

    [Fact]
    public void AClosedReaderRefusesAndClosingTwiceIsHarmless()
    {
        CsvReader reader = Csv.From(Stream("A\n1\n")).Open();
        Assert.True(reader.Read());

        reader.Close();
        reader.Close();
        reader.Dispose();

        Assert.True(reader.IsClosed);
        Assert.Throws<InvalidOperationException>(() => reader.Read());
        Assert.Throws<InvalidOperationException>(() => reader.GetString(0));
        Assert.Throws<InvalidOperationException>(() => reader.HasRows);
    }

    [Fact]
    public async Task ClosingInEveryWayReturnsTheBufferOnlyOnce()
    {
        // A buffer returned twice to the pool would be handed to two readers at once.
        for (int round = 0; round < 5; round++)
        {
            CsvReader first = Csv.From(Stream("A\nfirst\n")).Open();
            Assert.True(first.Read());
            first.Close();
            first.Dispose();
            await first.DisposeAsync();
            await first.CloseAsync();

            using CsvReader second = Csv.From(Stream("A\nsecond\n")).Open();
            using CsvReader third = Csv.From(Stream("A\nthird\n")).Open();

            Assert.True(second.Read());
            Assert.True(third.Read());
            Assert.Equal("second", second.GetString(0));
            Assert.Equal("third", third.GetString(0));
        }
    }

    [Fact]
    public async Task ReadAsyncOfAClosedReaderFaultsAndOfACancelledTokenIsCancelled()
    {
        CsvReader reader = Csv.From(Stream("A\n1\n2\n")).Open();
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(cancelled.Token));
        Assert.True(await reader.ReadAsync());

        reader.Close();
        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync());
    }

    [Fact]
    public void TheReaderCanBeEnumeratedAsRecords()
    {
        using CsvReader reader = Csv.From(Stream("A,B\n1,x\n2,y\n")).Open();

        List<string> seen = [];
        foreach (System.Data.IDataRecord record in reader)
        {
            seen.Add(record.GetString(0) + record.GetString(1));
        }

        Assert.Equal(["1x", "2y"], seen);
    }

    [Fact]
    public void FloatingPointNumbersTooLargeForTheTypeAreInfinityAndNegativeZeroKeepsItsSign()
    {
        using CsvReader reader = Csv.From(Stream("A,B,C,D,E,F\n1e999,-1e999,-0,-0.0,3.4028236E+38,-1e-999\n")).Open();
        Assert.True(reader.Read());

        Assert.Equal(double.PositiveInfinity, reader.GetDouble(0));
        Assert.Equal(double.NegativeInfinity, reader.GetDouble(1));
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(reader.GetDouble(2)));
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(reader.GetDouble(3)));
        Assert.Equal(float.PositiveInfinity, reader.GetFloat(4));
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(reader.GetDouble(5)));
        Assert.Equal(double.PositiveInfinity, Mapper<Doubles>.Map(new DoubleTexts { Value = "1e999" }).Value);
        Assert.Equal(long.MinValue, BitConverter.DoubleToInt64Bits(Mapper<Doubles>.Map(new DoubleTexts { Value = "-0" }).Value));
    }

    private sealed class DoubleTexts
    {
        public string? Value { get; set; }
    }

    private sealed class Doubles
    {
        public double Value { get; set; }
    }

    // ----- Allocation -----

#if NET8_0_OR_GREATER
    // Left out on .NET Framework: the .NET Standard build reads floats, GUIDs, time spans, dates in other forms and numbers over 18 digits through strings.
    [Fact]
    public void ReadingAllocatesNothingPerRowOrField()
    {
        StringBuilder text = new("Id,Price,Moment,Flag,Note,Maybe,Day\n");
        for (int i = 0; i < 20_000; i++)
        {
            text.Append(i).Append(',').Append(i).Append(".25,2026-01-02T03:04:05.1234567Z,").Append(i % 2 == 0 ? "true" : "false")
                .Append(",\"say \"\"hi\"\" ").Append(i).Append("\",").Append(i % 3 == 0 ? "" : "7").Append(",2026-01-02\n");
        }

        byte[] bytes = Bytes(text.ToString());

        // A first pass makes everything compile; the second is measured.
        for (int pass = 0; pass < 2; pass++)
        {
            using CsvReader reader = Csv.From(new MemoryStream(bytes)).Open();
            Assert.True(reader.Read());
            long before = GC.GetAllocatedBytesForCurrentThread();
            long sum = 0;
            int rows = 0;

            do
            {
                sum += reader.GetInt32(0);
                sum += (long)reader.GetDecimal(1);
                sum += reader.GetDateTime(2).Day;
                sum += reader.GetBoolean(3) ? 1 : 0;
                sum += reader.IsDBNull(5) ? 0 : reader.GetInt32(5);
                sum += reader.GetFieldValue<DateOnly>(6).Day;
                sum += reader.GetFieldValue<DateTimeOffset>(2).Day;
                rows++;
            }
            while (reader.Read());

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(20_000, rows);
            Assert.True(sum > 0);

            if (pass == 1)
            {
                // The smallest object is 24 bytes, so one per row would be 480,000. The limit leaves
                // room for what the runtime itself allocates on this thread now and then while it
                // recompiles code that has turned out to be hot.
                Assert.True(allocated < rows * 4, $"Allocated {allocated} bytes over {rows} rows");
            }
        }
    }
#endif

#if NETFRAMEWORK
    // The .NET Standard build reads whole numbers, plain decimals, booleans and ISO dates from the bytes. Floats, GUIDs,
    // time spans, dates in other forms and numbers over 18 digits go through strings and allocate, so they are left out.
    [Fact]
    public void ReadingTheKindsReadFromBytesAllocatesNothingPerRowOrField()
    {
        StringBuilder text = new("Id,Big,Price,Moment,Flag,Note,Maybe\n");
        for (int i = 0; i < 20_000; i++)
        {
            text.Append(i).Append(',').Append(9_000_000_000L + i).Append(',').Append(i).Append(".25,2026-01-02T03:04:05.1234567Z,")
                .Append(i % 2 == 0 ? "true" : "false").Append(",\"say \"\"hi\"\" ").Append(i).Append("\",").Append(i % 3 == 0 ? "" : "7").Append('\n');
        }

        byte[] bytes = Bytes(text.ToString());

        // A first pass makes everything compile; the second is measured.
        for (int pass = 0; pass < 2; pass++)
        {
            using CsvReader reader = Csv.From(new MemoryStream(bytes)).Open();
            Assert.True(reader.Read());
            long before = GC.GetAllocatedBytesForCurrentThread();
            long sum = 0;
            int rows = 0;

            do
            {
                sum += reader.GetInt32(0);
                sum += reader.GetInt64(1);
                sum += (long)reader.GetDecimal(2);
                sum += reader.GetDateTime(3).Day;
                sum += reader.GetFieldValue<DateTimeOffset>(3).Day;
                sum += reader.GetBoolean(4) ? 1 : 0;
                sum += reader.IsDBNull(6) ? 0 : reader.GetInt32(6);
                rows++;
            }
            while (reader.Read());

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(20_000, rows);
            Assert.True(sum > 0);

            if (pass == 1)
            {
                // As for the other builds: one object per row would be 480,000 bytes at least, and the limit
                // leaves room for what the runtime itself allocates on this thread now and then.
                Assert.True(allocated < rows * 4, $"Allocated {allocated} bytes over {rows} rows");
            }
        }
    }
#endif

    [Fact]
    public void ReadAsyncCompletesAtOnceAndAllocatesNothingWhileTheBufferHoldsTheRow()
    {
        StringBuilder text = new("Id,Name\n");
        for (int i = 0; i < 3000; i++)
        {
            text.Append(i).Append(",name\n");
        }

        byte[] bytes = Bytes(text.ToString());

        for (int pass = 0; pass < 2; pass++)
        {
            using CsvReader reader = Csv.From(new MemoryStream(bytes)).Open();
            Task<bool> first = reader.ReadAsync();
            Assert.True(first.IsCompletedSuccessfully);
            long before = GC.GetAllocatedBytesForCurrentThread();
            int rows = 1;

            // No assertion inside the loop: asserting allocates too.
            int wrong = 0;
            for (; rows < 2500; rows++)
            {
                Task<bool> next = reader.ReadAsync();

                // The task is complete when its result is read, so nothing blocks; awaiting it would allocate.
#pragma warning disable xUnit1031
                if (!next.IsCompletedSuccessfully || !next.Result || reader.GetInt32(0) != rows)
#pragma warning restore xUnit1031
                {
                    wrong++;
                }
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0, wrong);

            if (pass == 1)
            {
                // A task per read would be 72 bytes each; the limit leaves room for the runtime's own.
                Assert.True(allocated < rows * 8, $"Allocated {allocated} bytes over {rows} asynchronous reads");
            }
        }
    }

    // ----- Rows as objects -----

    private sealed class Full
    {
        public int Id { get; set; }
        public long Big { get; set; }
        public short Small { get; set; }
        public byte Tiny { get; set; }
        public decimal Price { get; set; }
        public double Ratio { get; set; }
        public float Single { get; set; }
        public bool Flag { get; set; }
        public DateTime Moment { get; set; }
        public DateTimeOffset Stamp { get; set; }
#if NET8_0_OR_GREATER
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
#endif
        public TimeSpan Span { get; set; }
        public Guid Reference { get; set; }
        public string? Name { get; set; }
        public Level Level { get; set; }
    }

    private const string FullHeader = "Id,Big,Small,Tiny,Price,Ratio,Single,Flag,Moment,Stamp,Day,Clock,Span,Reference,Name,Level\n";

    private const string FullRow = "7,-9000000000,-5,200,12.50,0.5,1.25,TRUE,2026-01-02T03:04:05Z,2026-01-02T03:04:05+02:00,2026-01-02,03:04:05,1.02:03:04,"
        + "7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11,\"Æble, \"\"fresh\"\"\",High\n";

    private static void AssertFull(Full row)
    {
        Assert.Equal(7, row.Id);
        Assert.Equal(-9_000_000_000, row.Big);
        Assert.Equal(-5, row.Small);
        Assert.Equal(200, row.Tiny);
        Assert.Equal(12.50m, row.Price);
        Assert.Equal(2, decimal.GetBits(row.Price)[3] >> 16 & 0xFF);
        Assert.Equal(0.5, row.Ratio);
        Assert.Equal(1.25f, row.Single);
        Assert.True(row.Flag);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), row.Moment);
        Assert.Equal(DateTimeKind.Utc, row.Moment.Kind);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), row.Stamp);
        Assert.Equal(TimeSpan.FromHours(2), row.Stamp.Offset);
#if NET8_0_OR_GREATER
        Assert.Equal(new DateOnly(2026, 1, 2), row.Day);
        Assert.Equal(new TimeOnly(3, 4, 5), row.Clock);
#endif
        Assert.Equal(new TimeSpan(1, 2, 3, 4), row.Span);
        Assert.Equal(Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11"), row.Reference);
        Assert.Equal("Æble, \"fresh\"", row.Name);
        Assert.Equal(Level.High, row.Level);
    }

    [Fact]
    public void EveryParsedTypeIsMappedOntoAClass()
    {
        Full row = Assert.Single(Mapper<Full>.Stream(Csv.From(Stream(FullHeader + FullRow))));

        AssertFull(row);
    }

    [Fact]
    public async Task EveryParsedTypeIsMappedAsynchronously()
    {
        List<Full> rows = [];
        await foreach (Full row in Mapper<Full>.StreamAsync(Csv.From(Stream(FullHeader + FullRow + FullRow))))
        {
            rows.Add(row);
        }

        Assert.Equal(2, rows.Count);
        AssertFull(rows[0]);
        AssertFull(rows[1]);
    }

#if NET8_0_OR_GREATER
    private sealed record Positional(int Id, string? Name, decimal Price, DateOnly Day, int? Maybe);
#else
    private sealed record Positional(int Id, string? Name, decimal Price, int? Maybe);
#endif

    private struct Plain
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public long Field;
    }

    private readonly record struct Pair(int A, string? B, bool? C);

    [Fact]
    public void RowsAreMappedOntoRecordsAndStructs()
    {
        const string Text = "Id,Name,Price,Day,Maybe,Field,A,B,C\n1,x,2.50,2026-01-02,,9,3,y,\n2,\"\",0.10,2026-02-03,5,8,4,,true\n";

        List<Positional> records = [.. Mapper<Positional>.Stream(Csv.From(Stream(Text)))];
#if NET8_0_OR_GREATER
        Assert.Equal(new Positional(1, "x", 2.50m, new DateOnly(2026, 1, 2), null), records[0]);
        Assert.Equal(new Positional(2, "", 0.10m, new DateOnly(2026, 2, 3), 5), records[1]);
#else
        Assert.Equal(new Positional(1, "x", 2.50m, null), records[0]);
        Assert.Equal(new Positional(2, "", 0.10m, 5), records[1]);
#endif

        List<Plain> structs = [.. Mapper<Plain>.Stream(Csv.From(Stream(Text)))];
        Assert.Equal(2, structs.Count);
        Assert.Equal("x", structs[0].Name);
        Assert.Equal(9, structs[0].Field);
        Assert.Equal(8, structs[1].Field);

        List<Pair> pairs = [.. Mapper<Pair>.Stream(Csv.From(Stream(Text)))];
        Assert.Equal(new Pair(3, "y", null), pairs[0]);
        Assert.Equal(new Pair(4, null, true), pairs[1]);
    }

    private sealed class Partial
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string Untouched { get; set; } = "default";
        public int Missing { get; set; } = 41;
    }

    [Fact]
    public void MembersWithoutAColumnAreLeftAndColumnsWithoutAMemberAreIgnored()
    {
        Partial row = Assert.Single(Mapper<Partial>.Stream(Csv.From(Stream("Id,Name,Unused,Other\n1,a,zzz,2\n"))));

        Assert.Equal(1, row.Id);
        Assert.Equal("a", row.Name);
        Assert.Equal("default", row.Untouched);
        Assert.Equal(41, row.Missing);
    }

    private sealed class Nullable_
    {
        public int? A { get; set; }
        public long? B { get; set; }
        public decimal? C { get; set; }
        public DateTime? D { get; set; }
        public Guid? E { get; set; }
        public bool? F { get; set; }
        public double? G { get; set; }
        public Level? H { get; set; }
        public string? I { get; set; }
#if NET8_0_OR_GREATER
        public DateOnly? J { get; set; }
#endif
        public DateTimeOffset? K { get; set; }
        public TimeSpan? L { get; set; }
    }

    [Fact]
    public void NullableMembersTakeNullFromAnEmptyFieldAndTheValueFromAFullOne()
    {
        const string Header = "A,B,C,D,E,F,G,H,I,J,K,L\n";
        List<Nullable_> rows = [.. Mapper<Nullable_>.Stream(Csv.From(Stream(Header + ",,,,,,,,,,,\n1,2,3.50,2026-01-02,7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11,0,1.5,2,\"\",2026-01-02,2026-01-02T03:04:05Z,00:00:01\n")))];

        Nullable_ empty = rows[0];
        Assert.Null(empty.A);
        Assert.Null(empty.B);
        Assert.Null(empty.C);
        Assert.Null(empty.D);
        Assert.Null(empty.E);
        Assert.Null(empty.F);
        Assert.Null(empty.G);
        Assert.Null(empty.H);
        Assert.Null(empty.I);
#if NET8_0_OR_GREATER
        Assert.Null(empty.J);
#endif
        Assert.Null(empty.K);
        Assert.Null(empty.L);

        Nullable_ full = rows[1];
        Assert.Equal(1, full.A);
        Assert.Equal(2, full.B);
        Assert.Equal(3.50m, full.C);
        Assert.Equal(new DateTime(2026, 1, 2), full.D);
        Assert.Equal(Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11"), full.E);
        Assert.False(full.F);
        Assert.Equal(1.5, full.G);
        Assert.Equal(Level.High, full.H);
        Assert.Equal("", full.I);
#if NET8_0_OR_GREATER
        Assert.Equal(new DateOnly(2026, 1, 2), full.J);
#endif
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), full.K);
        Assert.Equal(TimeSpan.FromSeconds(1), full.L);
    }

    private sealed class Levels
    {
        public Level Level { get; set; }
        public Level? Maybe { get; set; }
    }

    [Fact]
    public void EnumsAreReadByNameAndByNumber()
    {
        List<Levels> rows = [.. Mapper<Levels>.Stream(Csv.From(Stream("Level,Maybe\nHigh,Low\n2,1\nLow,\n")))];

        Assert.Equal(Level.High, rows[0].Level);
        Assert.Equal(Level.Low, rows[0].Maybe);
        Assert.Equal(Level.High, rows[1].Level);
        Assert.Equal(Level.Low, rows[1].Maybe);
        Assert.Equal(Level.Low, rows[2].Level);
        Assert.Null(rows[2].Maybe);
    }

    private sealed class Wide
    {
        public uint U { get; set; }
        public ulong UL { get; set; }
        public sbyte S { get; set; }
        public ushort US { get; set; }
        public char C { get; set; }
        public float F { get; set; }
    }

    [Fact]
    public void TypesTheReaderDoesNotParseGoThroughTheEnginesTextConversions()
    {
        Wide row = Assert.Single(Mapper<Wide>.Stream(Csv.From(Stream("U,UL,S,US,C,F\n4000000000,18446744073709551615,-5,65535,x,1.5\n"))));

        Assert.Equal(4_000_000_000u, row.U);
        Assert.Equal(ulong.MaxValue, row.UL);
        Assert.Equal(-5, row.S);
        Assert.Equal(65535, row.US);
        Assert.Equal('x', row.C);
        Assert.Equal(1.5f, row.F);
    }

    [Fact]
    public void ARowOfAnotherShapeIsNotFoldedButMappedOneObjectPerRow()
    {
        const string Text = "Id,Customer,LinesId,LinesProduct\n1,Ann,10,Anvil\n1,Ann,11,Saw\n2,Bob,12,Drill\n";

        List<OrderRow> rows = [.. Mapper<OrderRow>.Stream(Csv.From(Stream(Text)))];

        Assert.Equal(3, rows.Count);
        Assert.Equal([1, 1, 2], rows.Select(row => row.Id));
    }

    private sealed class OrderRow
    {
        public int Id { get; set; }
        public string? Customer { get; set; }
        public int LinesId { get; set; }
        public string? LinesProduct { get; set; }
    }

    [Fact]
    public void AFileWithNoRowsOrNoColumnsGivesNothing()
    {
        Assert.Empty(Mapper<Full>.Stream(Csv.From(Stream(FullHeader))));
        Assert.Empty(Mapper<Full>.Stream(Csv.From(Stream(""))));
        Assert.Empty(Mapper<Full>.Stream(Csv.From(Stream("\n\n\r\n"))));
        Assert.Empty(Mapper<Full>.Stream(Csv.From(Stream("﻿"))));

        using CsvReader empty = Csv.From(Stream("")).Open();
        Assert.Equal(0, empty.FieldCount);
        Assert.False(empty.HasRows);
        Assert.False(empty.Read());

        using CsvReader headerOnly = Csv.From(Stream("A,B\n")).Open();
        Assert.Equal(2, headerOnly.FieldCount);
        Assert.False(headerOnly.HasRows);
        Assert.False(headerOnly.Read());
    }

    [Fact]
    public async Task AFileWithNoRowsOrNoColumnsGivesNothingAsynchronously()
    {
        await foreach (Full row in Mapper<Full>.StreamAsync(Csv.From(Stream(""))))
        {
            Assert.Fail("No row expected: " + row.Id);
        }

        await foreach (Full row in Mapper<Full>.StreamAsync(Csv.From(Stream(FullHeader))))
        {
            Assert.Fail("No row expected: " + row.Id);
        }
    }

    private sealed class IdAndName
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public decimal Price { get; set; }
    }

    [Fact]
    public void FilesWithTheSameNamesInAnotherOrderOrWithFewerColumnsAreMappedByTheirOwnHeader()
    {
        // The mapper is compiled for each file's columns, never reused for a file that merely looks alike.
        for (int round = 0; round < 3; round++)
        {
            IdAndName first = Assert.Single(Mapper<IdAndName>.Stream(Csv.From(Stream("Id,Name,Price\n1,a,1.5\n"))));
            IdAndName swapped = Assert.Single(Mapper<IdAndName>.Stream(Csv.From(Stream("Price,Name,Id\n2.5,b,2\n"))));
            IdAndName fewer = Assert.Single(Mapper<IdAndName>.Stream(Csv.From(Stream("Name,Id\nc,3\n"))));
            IdAndName extra = Assert.Single(Mapper<IdAndName>.Stream(Csv.From(Stream("Other,Id,Name,Price\nzzz,4,d,4.5\n"))));
            IdAndName lower = Assert.Single(Mapper<IdAndName>.Stream(Csv.From(Stream("id,PRICE,name\n5,5.5,e\n"))));

            Assert.Equal((1, "a", 1.5m), (first.Id, first.Name, first.Price));
            Assert.Equal((2, "b", 2.5m), (swapped.Id, swapped.Name, swapped.Price));
            Assert.Equal((3, "c", 0m), (fewer.Id, fewer.Name, fewer.Price));
            Assert.Equal((4, "d", 4.5m), (extra.Id, extra.Name, extra.Price));
            Assert.Equal((5, "e", 5.5m), (lower.Id, lower.Name, lower.Price));
        }
    }

    [Fact]
    public void ACsvFileAndAnotherReaderOfTextWithTheSameColumnNamesAreEachMappedTheirOwnWay()
    {
        using Microsoft.Data.Sqlite.SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using (Microsoft.Data.Sqlite.SqliteCommand create = connection.CreateCommand())
        {
            create.CommandText = "create table T (Id text, Name text, Price text); insert into T values ('7', 'x', '7.25')";
            create.ExecuteNonQuery();
        }

        for (int round = 0; round < 2; round++)
        {
            IdAndName fromFile = Assert.Single(Mapper<IdAndName>.Stream(Csv.From(Stream("Id,Name,Price\n1,a,1.5\n"))));
            IdAndName fromDatabase = Assert.Single(connection.Query<IdAndName>("select * from T"));

            Assert.Equal((1, "a", 1.5m), (fromFile.Id, fromFile.Name, fromFile.Price));
            Assert.Equal((7, "x", 7.25m), (fromDatabase.Id, fromDatabase.Name, fromDatabase.Price));
        }
    }

    // ----- Closing -----

    private sealed class Recording(byte[] bytes) : MemoryStream(bytes)
    {
        public int Disposals { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposals++;
            }

            base.Dispose(disposing);
        }
    }

    private static string ManyRows()
    {
        StringBuilder text = new("Id,Name\n");
        for (int i = 0; i < 100; i++)
        {
            text.Append(i).Append(",n").Append(i).Append('\n');
        }

        return text.ToString();
    }

    [Fact]
    public void AbandoningTheEnumerationHalfWayClosesTheStream()
    {
        Recording stream = new(Bytes(ManyRows()));

        foreach (OrderRow row in Mapper<OrderRow>.Stream(Csv.From(stream)))
        {
            if (row.Id == 3)
            {
                break;
            }
        }

        Assert.Equal(1, stream.Disposals);
    }

    [Fact]
    public void DisposingAnEnumeratorThatNeverMovedClosesNothingAndOneThatMovedClosesTheStream()
    {
        Recording stream = new(Bytes(ManyRows()));
        IEnumerable<OrderRow> rows = Mapper<OrderRow>.Stream(Csv.From(stream));

        using (rows.GetEnumerator())
        {
        }

        Assert.Equal(0, stream.Disposals);

        using (IEnumerator<OrderRow> enumerator = rows.GetEnumerator())
        {
            Assert.True(enumerator.MoveNext());
        }

        Assert.Equal(1, stream.Disposals);
    }

    [Fact]
    public async Task AbandoningTheAsynchronousEnumerationHalfWayClosesTheStream()
    {
        Recording stream = new(Bytes(ManyRows()));

        await foreach (OrderRow row in Mapper<OrderRow>.StreamAsync(Csv.From(stream)))
        {
            if (row.Id == 3)
            {
                break;
            }
        }

        Assert.Equal(1, stream.Disposals);
    }

    [Fact]
    public async Task ACancelledAsynchronousEnumerationClosesTheStream()
    {
        Recording stream = new(Bytes(ManyRows()));
        using CancellationTokenSource source = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (OrderRow row in Mapper<OrderRow>.StreamAsync(Csv.From(stream), source.Token))
            {
                if (row.Id == 3)
                {
                    await source.CancelAsync();
                }
            }

            // The rows may all be in the buffer, so that nothing checks the token again.
            source.Token.ThrowIfCancellationRequested();
        });

        Assert.Equal(1, stream.Disposals);
    }

    [Fact]
    public void ALeftOpenStreamIsNotDisposedByTheEnumerationOrTheReader()
    {
        Recording stream = new(Bytes(ManyRows()));
        Assert.Equal(100, Mapper<OrderRow>.Stream(Csv.From(stream, leaveOpen: true)).Count());
        Assert.Equal(0, stream.Disposals);

        stream.Position = 0;
        using (CsvReader reader = Csv.From(stream, leaveOpen: true).Open())
        {
            Assert.True(reader.Read());
        }

        Assert.Equal(0, stream.Disposals);
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void AStreamIsClosedWhenTheHeaderIsBad()
    {
        Recording stream = new(Bytes("\"unclosed\n1,2\n"));

        Assert.Throws<FormatException>(() => Csv.From(stream).Open());

        Assert.Equal(1, stream.Disposals);
    }

    [Fact]
    public void AStreamIsClosedWhenTheOptionsAreBad()
    {
        Recording stream = new(Bytes("A,B\n1,2\n"));

        Assert.Throws<ArgumentException>(() => Csv.From(stream, new CsvOptions { Delimiter = '"' }).Open());

        Assert.Equal(1, stream.Disposals);

        Recording left = new(Bytes("A,B\n1,2\n"));
        Assert.Throws<ArgumentException>(() => Csv.From(left, new CsvOptions { Delimiter = '"' }, leaveOpen: true).Open());
        Assert.Equal(0, left.Disposals);
    }

    [Fact]
    public void AFileOnDiskIsClosedWhenTheEnumerationIsAbandoned()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, ManyRows());

            foreach (OrderRow row in Mapper<OrderRow>.Stream(Csv.File(path)))
            {
                if (row.Id == 2)
                {
                    break;
                }
            }

            // A file still open would refuse to be rewritten.
            File.WriteAllText(path, "x");

            using (CsvReader reader = Csv.File(path).Open())
            {
                Assert.True(reader.FieldCount > 0);
            }

            File.Delete(path);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFileOnDiskIsReadAsynchronously()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, ManyRows());
            int count = 0;

            await foreach (OrderRow row in Mapper<OrderRow>.StreamAsync(Csv.File(path)))
            {
                Assert.Equal(count++, row.Id);
            }

            Assert.Equal(100, count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ABadPathOrStreamIsRefusedAtOnceAndAMissingFileWhenTheEnumerationStarts()
    {
        Assert.Throws<ArgumentException>(() => Mapper<Full>.Stream(Csv.File("")));
        Assert.Throws<ArgumentNullException>(() => Mapper<Full>.Stream(Csv.File(null!)));
        Assert.Throws<ArgumentNullException>(() => Mapper<Full>.Stream(Csv.From((Stream)null!)));
        Assert.Throws<ArgumentNullException>(() => Csv.From((Stream)null!).Open());
        Assert.Throws<ArgumentException>(() => Mapper<Full>.StreamAsync(Csv.File("")));
        Assert.Throws<ArgumentNullException>(() => Mapper<Full>.StreamAsync(Csv.From((Stream)null!)));
        Assert.Throws<FileNotFoundException>(() => Csv.File(Path.Combine(Path.GetTempPath(), "no-such-file-" + Guid.NewGuid() + ".csv")).Open());
        Assert.Throws<FileNotFoundException>(
            () => Mapper<Full>.Stream(Csv.File(Path.Combine(Path.GetTempPath(), "no-such-file-" + Guid.NewGuid() + ".csv"))).ToList());
    }

    // ----- Encodings -----

    /// <summary>A stream that gives a few bytes a read, so that a byte order mark or a character may be cut in two.</summary>
    private sealed class Trickle(byte[] bytes, int step) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Take(buffer.AsSpan(offset, count));

#if !NETFRAMEWORK
        public override int Read(Span<byte> buffer) => Take(buffer);
#endif

        private int Take(Span<byte> buffer)
        {
            int count = Math.Min(Math.Min(step, buffer.Length), bytes.Length - _position);
            bytes.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private const string Accents = "Id,Name\n1,Æble øl\n2,\"日本語 😀\"\n";

    private static void AssertAccents(CsvReader reader)
    {
        Assert.Equal("Name", reader.GetName(1));
        Assert.True(reader.Read());
        Assert.Equal("Æble øl", reader.GetString(1));
        Assert.True(reader.Read());
        Assert.Equal("日本語 😀", reader.GetString(1));
        Assert.False(reader.Read());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(1000)]
    public void Utf8WithAndWithoutAMarkIsRead(int step)
    {
        byte[] plain = Bytes(Accents);
        byte[] marked = [.. Encoding.UTF8.GetPreamble(), .. plain];

        using (CsvReader reader = Csv.From(new Trickle(plain, step)).Open())
        {
            AssertAccents(reader);
        }

        using (CsvReader reader = Csv.From(new Trickle(marked, step)).Open())
        {
            Assert.Equal("Id", reader.GetName(0));
            AssertAccents(reader);
        }

        using (CsvReader reader = Csv.From(new Trickle(marked, step), new CsvOptions { Encoding = Encoding.UTF8 }).Open())
        {
            Assert.Equal("Id", reader.GetName(0));
            AssertAccents(reader);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(1000)]
    public void Utf16WithAMarkIsFollowedWhateverTheEncodingOption(int step)
    {
        byte[] little = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Accents)];
        byte[] big = [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Accents)];

        foreach (byte[] file in new[] { little, big })
        {
            using (CsvReader reader = Csv.From(new Trickle(file, step)).Open())
            {
                Assert.Equal("Id", reader.GetName(0));
                AssertAccents(reader);
            }
        }

        using (CsvReader reader = Csv.From(new Trickle(little, step), new CsvOptions { Encoding = Encoding.Unicode }).Open())
        {
            Assert.Equal("Id", reader.GetName(0));
            AssertAccents(reader);
        }

        using (CsvReader reader = Csv.From(new Trickle(big, step), new CsvOptions { Encoding = Encoding.BigEndianUnicode }).Open())
        {
            Assert.Equal("Id", reader.GetName(0));
            AssertAccents(reader);
        }
    }

    [Fact]
    public void Utf16WithoutAMarkIsReadWhenTheEncodingIsGiven()
    {
        byte[] little = Encoding.Unicode.GetBytes(Accents);

        using CsvReader reader = Csv.From(new MemoryStream(little), new CsvOptions { Encoding = new UnicodeEncoding(false, false) }).Open();

        Assert.Equal("Id", reader.GetName(0));
        AssertAccents(reader);
    }

    [Fact]
    public void ALatin1EncodingIsTranscoded()
    {
        Encoding latin1 = Encoding.Latin1;
        byte[] bytes = latin1.GetBytes("Id,Name\n1,Æble øl é\n2,\"ÿ, ü\"\n");

        using CsvReader reader = Csv.From(new MemoryStream(bytes), new CsvOptions { Encoding = latin1 }).Open();

        Assert.True(reader.Read());
        Assert.Equal("Æble øl é", reader.GetString(1));
        Assert.True(reader.Read());
        Assert.Equal("ÿ, ü", reader.GetString(1));
        Assert.False(reader.Read());
    }

    [Fact]
    public void AnEncodingGivenIsUsedEvenWhenTheFileStartsWithBytesThatLookLikeAMark()
    {
        // Latin-1 "ÿþ" is the byte pair of a UTF-16 mark; with an encoding named, it is text.
        byte[] bytes = Encoding.Latin1.GetBytes("ÿþ,B\n1,2\n");

        using CsvReader reader = Csv.From(new MemoryStream(bytes), new CsvOptions { Encoding = Encoding.Latin1 }).Open();

        Assert.Equal("ÿþ", reader.GetName(0));
    }

    [Fact]
    public void AFileOfOneOrTwoBytesIsRead()
    {
        using (CsvReader reader = Csv.From(Stream("a"), new CsvOptions { HasHeader = false }).Open())
        {
            Assert.True(reader.Read());
            Assert.Equal("a", reader.GetString(0));
        }

        using (CsvReader reader = Csv.From(Stream("ab"), new CsvOptions { HasHeader = false }).Open())
        {
            Assert.True(reader.Read());
            Assert.Equal("ab", reader.GetString(0));
        }

        using (CsvReader reader = Csv.From(Stream("a,"), new CsvOptions { HasHeader = false }).Open())
        {
            Assert.True(reader.Read());
            Assert.True(reader.IsDBNull(1));
        }

        using (CsvReader reader = Csv.From(new MemoryStream([0xFF]), new CsvOptions { HasHeader = false }).Open())
        {
            Assert.True(reader.Read());
            Assert.Equal(1, reader.FieldCount);
        }
    }

    // ----- Options -----

    [Theory]
    [InlineData('"')]
    [InlineData('\n')]
    [InlineData('\r')]
    [InlineData('\0')]
    [InlineData('é')]
    [InlineData('日')]
    [InlineData('\u0080')]
    public void ADelimiterThatIsNotOneAsciiCharacterIsRefused(char delimiter)
    {
        Assert.Throws<ArgumentException>(() => Csv.From(Stream("A\n1\n"), new CsvOptions { Delimiter = delimiter }).Open());
        Assert.Throws<ArgumentException>(() => Mapper<Full>.Stream(Csv.From(Stream("A\n1\n"), new CsvOptions { Delimiter = delimiter })).ToList());
    }

    [Fact]
    public async Task ADelimiterThatIsNotAsciiIsRefusedByTheAsynchronousFormToo()
    {
        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await foreach (Full row in Mapper<Full>.StreamAsync(Csv.From(Stream("A\n1\n"), new CsvOptions { Delimiter = 'é' })))
            {
                Assert.Fail("No row expected: " + row.Id);
            }
        });
    }

    [Theory]
    [InlineData(' ')]
    [InlineData('\t')]
    [InlineData(';')]
    [InlineData('|')]
    [InlineData('\u007f')]
    [InlineData('\u0001')]
    [InlineData('a')]
    public void AnyOtherAsciiDelimiterWorks(char delimiter)
    {
        string text = "A" + delimiter + "B\n1" + delimiter + "\"x" + delimiter + "y\"\n";

        using CsvReader reader = Csv.From(Stream(text), new CsvOptions { Delimiter = delimiter }).Open();

        Assert.Equal("B", reader.GetName(1));
        Assert.True(reader.Read());
        Assert.Equal("x" + delimiter + "y", reader.GetString(1));
    }

    [Fact]
    public void InvalidColumnsAreRefused()
    {
        Assert.Throws<ArgumentException>(() => Csv.From(Stream("A\n1\n"), new CsvOptions { Columns = [] }).Open());
        Assert.Throws<ArgumentException>(() => Csv.From(Stream("A\n1\n"), new CsvOptions { Columns = ["A", null!] }).Open());
        Assert.Throws<ArgumentException>(() => Csv.From(Stream("A\n1\n"), new CsvOptions { Columns = [null!] }).Open());
    }

    [Fact]
    public void ColumnsMustMatchTheFieldsOfEveryRowAndOfTheHeader()
    {
        // With a header, the header row is skipped and must have as many fields as Columns.
        FormatException header = Assert.Throws<FormatException>(
            () => Csv.From(Stream("x,y,z\n1,2\n"), new CsvOptions { Columns = ["A", "B"] }).Open());
        Assert.Contains("Line 1", header.Message);

        using CsvReader reader = Csv.From(Stream("x,y\n1,2\n3\n"), new CsvOptions { Columns = ["A", "B"] }).Open();
        Assert.True(reader.Read());
        FormatException row = Assert.Throws<FormatException>(() => reader.Read());
        Assert.Contains("Line 3 has 1 fields, expected 2", row.Message);

        FormatException headerless = Assert.Throws<FormatException>(() =>
        {
            using CsvReader other = Csv.From(Stream("1,2,3\n"), new CsvOptions { HasHeader = false, Columns = ["A", "B"] }).Open();
            other.Read();
        });
        Assert.Contains("Line 1 has 3 fields, expected 2", headerless.Message);
    }

    [Fact]
    public void ColumnsReplaceTheHeaderAndMapOntoMembers()
    {
        List<OrderRow> withHeader = [.. Mapper<OrderRow>.Stream(Csv.From(Stream("a,b,c,d\n1,Ann,10,Anvil\n"), new CsvOptions { Columns = ["Id", "Customer", "LinesId", "LinesProduct"] }))];
        List<OrderRow> withoutHeader = [.. Mapper<OrderRow>.Stream(Csv.From(Stream("1,Ann,10,Anvil\n"), new CsvOptions { HasHeader = false, Columns = ["Id", "Customer", "LinesId", "LinesProduct"] }))];

        Assert.Equal("Anvil", withHeader[0].LinesProduct);
        Assert.Equal("Anvil", withoutHeader[0].LinesProduct);
        Assert.Equal(10, withoutHeader[0].LinesId);
    }

    [Fact]
    public void WithoutAHeaderTheFirstRowIsDataAndTheNamesAreColumnN()
    {
        using CsvReader reader = Csv.From(Stream("1,a\n2,b\n"), new CsvOptions { HasHeader = false }).Open();

        Assert.Equal(["Column1", "Column2"], [reader.GetName(0), reader.GetName(1)]);
        Assert.True(reader.HasRows);
        Assert.True(reader.Read());
        Assert.Equal(1, reader.Line);
        Assert.Equal("1", reader.GetString(0));
        Assert.True(reader.Read());
        Assert.Equal(2, reader.Line);
        Assert.False(reader.Read());
    }

    [Fact]
    public void HeaderNamesAreTakenAsWritten()
    {
        using CsvReader reader = Csv.From(Stream("\" Id \",a b,\"x\"\"y\",,Ünï\n")).Open();

        Assert.Equal([" Id ", "a b", "x\"y", "", "Ünï"], Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
    }

    [Fact]
    public void HasRowsBeforeTheFirstReadDoesNotLoseTheRowAndReadAfterItAddsNone()
    {
        using CsvReader reader = Csv.From(Stream("A\n1\n2\n")).Open();

        Assert.True(reader.HasRows);
        Assert.True(reader.HasRows);
        Assert.True(reader.Read());
        Assert.Equal("1", reader.GetString(0));
        Assert.True(reader.Read());
        Assert.Equal("2", reader.GetString(0));
        Assert.False(reader.Read());
        Assert.True(reader.HasRows);
    }

    // ----- The engine's date text -----

    private sealed class Moments
    {
        public DateTime Plain { get; set; }
        public DateTime Utc { get; set; }
        public DateTime Local { get; set; }
        public DateTimeOffset Offset { get; set; }
        public DateTimeOffset Zero { get; set; }
#if NET8_0_OR_GREATER
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
#endif
        public DateTime? Maybe { get; set; }
        public DateTime Whole { get; set; }
    }

    private sealed class MomentTexts
    {
        public string? Plain { get; set; }
        public string? Utc { get; set; }
        public string? Local { get; set; }
        public string? Offset { get; set; }
        public string? Zero { get; set; }
        public string? Day { get; set; }
        public string? Clock { get; set; }
        public string? Maybe { get; set; }
        public string? Whole { get; set; }
    }

    private static Moments SomeMoments() => new()
    {
        Plain = new DateTime(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Unspecified).AddTicks(9),
        Utc = new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc),
        Local = new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Local).AddTicks(1234567),
        Offset = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromMinutes(330)).AddTicks(5),
        Zero = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
#if NET8_0_OR_GREATER
        Day = new DateOnly(2026, 2, 28),
        Clock = new TimeOnly(13, 14, 15, 160),
#endif
        Maybe = new DateTime(2020, 2, 29),
        Whole = new DateTime(2026, 1, 2),
    };

    [Fact]
    public void DatesGoToTextAsIso8601()
    {
        Moments moments = SomeMoments();

        MomentTexts texts = Mapper<MomentTexts>.Map(moments);

        Assert.Equal("2026-01-02T03:04:05.6780009", texts.Plain);
        Assert.Equal("2026-12-31T23:59:59Z", texts.Utc);
        Assert.Equal(moments.Local.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", Invariant), texts.Local);
        Assert.Equal("2026-01-02T03:04:05.0000005+05:30", texts.Offset);
        Assert.Equal("2026-01-02T03:04:05+00:00", texts.Zero);
#if NET8_0_OR_GREATER
        Assert.Equal("2026-02-28", texts.Day);
        Assert.Equal("13:14:15.16", texts.Clock);
#endif
        Assert.Equal("2020-02-29T00:00:00", texts.Maybe);
        Assert.Equal("2026-01-02T00:00:00", texts.Whole);
    }

    [Fact]
    public void IsoTextGoesBackToTheSameDatesWithTheSameTicksAndKind()
    {
        Moments moments = SomeMoments();

        Moments back = Mapper<Moments>.Map(Mapper<MomentTexts>.Map(moments));

        Assert.Equal(moments.Plain.Ticks, back.Plain.Ticks);
        Assert.Equal(DateTimeKind.Unspecified, back.Plain.Kind);
        Assert.Equal(moments.Local.Ticks, back.Local.Ticks);
        Assert.Equal(DateTimeKind.Local, back.Local.Kind);
        Assert.Equal(moments.Offset, back.Offset);
        Assert.Equal(moments.Offset.Offset, back.Offset.Offset);
        Assert.Equal(moments.Offset.Ticks, back.Offset.Ticks);
        Assert.Equal(moments.Zero, back.Zero);
#if NET8_0_OR_GREATER
        Assert.Equal(moments.Day, back.Day);
        Assert.Equal(moments.Clock, back.Clock);
#endif
        Assert.Equal(moments.Maybe, back.Maybe);
        Assert.Equal(moments.Whole.Ticks, back.Whole.Ticks);
    }

    [Fact]
    public void AUtcDateTimeComesBackFromTextAsTheSameTicksAndKind()
    {
        DateTime[] utcs = [new(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc), new(1, 1, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 7, 1, 12, 0, 0, 5, DateTimeKind.Utc)];

        foreach (DateTime utc in utcs)
        {
            Moments back = Mapper<Moments>.Map(Mapper<MomentTexts>.Map(new Moments { Utc = utc }));

            Assert.Equal(DateTimeKind.Utc, back.Utc.Kind);
            Assert.Equal(utc.Ticks, back.Utc.Ticks);
        }
    }

    [Fact]
    public void DatesRoundTripThroughTextAtTheEdgesOfTheCalendar()
    {
        DateTime[] edges =
        [
            DateTime.MinValue, DateTime.MaxValue, new DateTime(1600, 2, 29), new DateTime(1, 1, 1, 0, 0, 0, 1),
        ];

        foreach (DateTime edge in edges)
        {
            MomentTexts texts = Mapper<MomentTexts>.Map(new Moments { Plain = edge });
            Moments back = Mapper<Moments>.Map(texts);

            Assert.Equal(edge.Ticks, back.Plain.Ticks);
            Assert.Equal(edge.Kind, back.Plain.Kind);
        }

#if NET8_0_OR_GREATER
        MomentTexts extremes = Mapper<MomentTexts>.Map(
            new Moments { Offset = DateTimeOffset.MinValue, Zero = DateTimeOffset.MaxValue, Day = DateOnly.MaxValue, Clock = TimeOnly.MaxValue });
#else
        MomentTexts extremes = Mapper<MomentTexts>.Map(new Moments { Offset = DateTimeOffset.MinValue, Zero = DateTimeOffset.MaxValue });
#endif

        Assert.Equal("0001-01-01T00:00:00+00:00", extremes.Offset);
        Assert.Equal("9999-12-31T23:59:59.9999999+00:00", extremes.Zero);
#if NET8_0_OR_GREATER
        Assert.Equal("9999-12-31", extremes.Day);
        Assert.Equal("23:59:59.9999999", extremes.Clock);
#endif
    }
}
