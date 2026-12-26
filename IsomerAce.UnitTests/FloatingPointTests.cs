using IsomerAce.Data;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;

/// <summary>
/// Floats and doubles as text and back. Every runtime gives the same value for
/// the same text, and the text of a number reads back as the number.
/// </summary>
public sealed class FloatingPointTests
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public sealed class Numbers
    {
        public double Double { get; set; }

        public float Single { get; set; }
    }

    public sealed class NumberTexts
    {
        public string? Double { get; set; }

        public string? Single { get; set; }
    }

    private sealed class Row
    {
        public double Double { get; set; }

        public float Single { get; set; }

        public double? Maybe { get; set; }
    }

    private static string Text(double value) => Mapper<NumberTexts>.Map(new Numbers { Double = value }).Double!;

    private static string Text(float value) => Mapper<NumberTexts>.Map(new Numbers { Single = value }).Single!;

    private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

    private static int Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

    [Fact]
    public void ADoubleIsWrittenWithTheDigitsItNeeds()
    {
        Assert.Equal("0.30000000000000004", Text(0.1 + 0.2));
        Assert.Equal("0.3333333333333333", Text(1.0 / 3));
        Assert.Equal("0.1", Text(0.1));
        Assert.Equal("100", Text(100.0));
        Assert.Equal("-1.5", Text(-1.5));
        Assert.Equal("1E+20", Text(1e20));
        Assert.Equal("1E-05", Text(1e-5));
        Assert.Equal("0.0001", Text(1e-4));
        Assert.Equal("1000000000000000", Text(1e15));
        Assert.Equal("10000000000000000", Text(1e16));
        Assert.Equal("1E+17", Text(1e17));
        Assert.Equal("1.2345678901234568E+17", Text(123456789012345680.0));
        Assert.Equal("1.7976931348623157E+308", Text(double.MaxValue));
        Assert.Equal("-1.7976931348623157E+308", Text(double.MinValue));
        Assert.Equal("5E-324", Text(double.Epsilon));
    }

    [Fact]
    public void AFloatIsWrittenWithTheDigitsItNeeds()
    {
        Assert.Equal("0.33333334", Text(1f / 3));
        Assert.Equal("0.1", Text(0.1f));
        Assert.Equal("100", Text(100f));
        Assert.Equal("16777216", Text(16777216f));
        Assert.Equal("123456790", Text(123456789f));
        Assert.Equal("1E+09", Text(1e9f));
        Assert.Equal("1E-05", Text(1e-5f));
        Assert.Equal("3.4028235E+38", Text(float.MaxValue));
        Assert.Equal("-3.4028235E+38", Text(float.MinValue));
        Assert.Equal("1E-45", Text(float.Epsilon));
    }

    /// <summary>
    /// A power of two has less room below it than above, so its shortest
    /// text is not always the nearest digits: it can be the next ones up.
    /// </summary>
    [Fact]
    public void APowerOfTwoIsWrittenWithTheDigitsItNeeds()
    {
        Assert.Equal("5.960464477539063E-08", Text(Power(-24)));
        Assert.Equal("6.189700196426902E+26", Text(Power(89)));
        Assert.Equal("8.263199609878108E+121", Text(Power(405)));
        Assert.Equal("9.332636185032189E-302", Text(Power(-1000)));
        Assert.Equal("1.0715086071862673E+301", Text(Power(1000)));
        Assert.Equal("2.2250738585072014E-308", Text(Power(-1022)));
        Assert.Equal("1.5111572745182865E+23", Text(Power(77)));
        Assert.Equal("0.125", Text(Power(-3)));

        Assert.Equal("1.5474251E+26", Text((float)Power(87)));
        Assert.Equal("1.2379401E+27", Text((float)Power(90)));
        Assert.Equal("1.2621775E-29", Text((float)Power(-96)));
        Assert.Equal("0.0009765625", Text((float)Power(-10)));
        Assert.Equal("16777216", Text((float)Power(24)));
        Assert.Equal("1.1754944E-38", Text((float)Power(-126)));
        Assert.Equal("1.2676506E+30", Text((float)Power(100)));
    }

    private static double Power(int exponent) => Math.Pow(2, exponent);

    public sealed class MaybeNumber
    {
        public double? Value { get; set; }

        public float? Single { get; set; }
    }

    public sealed class MaybeText
    {
        public string? Value { get; set; }

        public string? Single { get; set; }
    }

    [Fact]
    public void ANullableDoubleOrFloatIsWrittenTheSameWay()
    {
        MaybeText text = Mapper<MaybeText>.Map(new MaybeNumber { Value = 0.1 + 0.2, Single = 1f / 3 });
        Assert.Equal("0.30000000000000004", text.Value);
        Assert.Equal("0.33333334", text.Single);
        Assert.Null(Mapper<MaybeText>.Map(new MaybeNumber()).Value);
    }

    [Fact]
    public void NegativeZeroNaNAndTheInfinitiesHaveTheirOwnText()
    {
        Assert.Equal("-0", Text(-0.0));
        Assert.Equal("0", Text(0.0));
        Assert.Equal("-0", Text(-0.0f));
        Assert.Equal("NaN", Text(double.NaN));
        Assert.Equal("Infinity", Text(double.PositiveInfinity));
        Assert.Equal("-Infinity", Text(double.NegativeInfinity));
        Assert.Equal("NaN", Text(float.NaN));
        Assert.Equal("Infinity", Text(float.PositiveInfinity));
        Assert.Equal("-Infinity", Text(float.NegativeInfinity));
    }

    [Fact]
    public void TheTextOfADoubleReadsBackAsTheSameBits()
    {
        Random random = new(20261216);
        byte[] bytes = new byte[8];
        List<double> values = [double.MaxValue, double.MinValue, double.Epsilon, -double.Epsilon, 0.1 + 0.2, -0.0, 1e15, 1e16, 1e17, 2.2250738585072014E-308, 4.35e-310];

        for (int i = 0; i < 3000; i++)
        {
            random.NextBytes(bytes);
            double any = BitConverter.ToDouble(bytes, 0);
            if (!double.IsNaN(any) && !double.IsInfinity(any))
            {
                values.Add(any);
            }

            values.Add(Math.Round(random.NextDouble() * Math.Pow(10, random.Next(-10, 20)), random.Next(0, 8)));
        }

        foreach (double value in values)
        {
            string text = Text(value);
            double back = Mapper<Numbers>.Map(new NumberTexts { Double = text }).Double;
            Assert.True(Bits(value) == Bits(back), $"{text} read back as {back.ToString("R", Invariant)}");
        }
    }

    /// <summary>The logarithm of a number just below a power of ten can be rounded to that power: its text has no digit too many for that.</summary>
    [Fact]
    public void ANumberBesideAPowerOfTenIsWrittenWithTheDigitsItNeeds()
    {
        Assert.Equal("9.999999999999999E-19", Text(Beside(1e-18, -1)));
        Assert.Equal("9.999999999999995E+124", Text(Beside(1e125, -2)));
        Assert.Equal("9.999999999999997E+22", Text(Beside(1e23, -1)));
        Assert.Equal("1E+23", Text(1e23));
        Assert.Equal("1.0000000000000001E+23", Text(Beside(1e23, 1)));
        Assert.Equal("999.9999999999999", Text(Beside(1000, -1)));
        Assert.Equal("1000.0000000000001", Text(Beside(1000, 1)));

        static double Beside(double value, int steps) => BitConverter.Int64BitsToDouble(Bits(value) + steps);
    }

    /// <summary>The number goes into the buffer as it is made: a string for some, which is a check of its digits.</summary>
    [Fact]
    public void AFloatAndADoubleGoIntoCsvWithoutAStringForEach()
    {
        const int count = 20_000;
        Row[] rows = [.. Enumerable.Range(1, count).Select(i => new Row { Double = i / 100.0, Single = i / 7f, Maybe = -i / 4.0 })];
        long smallest = long.MaxValue;

        for (int i = 0; i < 10; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Mapper.WriteAll(rows, Csv.To(System.IO.Stream.Null));
            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.True(smallest < count * 20L, $"{smallest / (double)count} bytes a row");
    }

    [Fact]
    public void TheTextOfAFloatReadsBackAsTheSameBits()
    {
        Random random = new(20261217);
        byte[] bytes = new byte[4];
        List<float> values = [float.MaxValue, float.MinValue, float.Epsilon, -float.Epsilon, 0.1f, -0.0f, 1e7f, 1e9f, 16777216f, 1.17549435E-38f, 1e-40f];

        for (int i = 0; i < 3000; i++)
        {
            random.NextBytes(bytes);
            float any = BitConverter.ToSingle(bytes, 0);
            if (!float.IsNaN(any) && !float.IsInfinity(any))
            {
                values.Add(any);
            }

            values.Add((float)Math.Round(random.NextDouble() * Math.Pow(10, random.Next(-8, 12)), random.Next(0, 6)));
        }

        foreach (float value in values)
        {
            string text = Text(value);
            float back = Mapper<Numbers>.Map(new NumberTexts { Single = text }).Single;
            Assert.True(Bits(value) == Bits(back), $"{text} read back as {back.ToString("R", Invariant)}");
        }
    }

    /// <summary>Texts and the numbers nearest to them, among them those that .NET Framework's own parser reads as a neighbour.</summary>
    private static readonly (string Text, double Double, float Single)[] Nearest =
    [
        ("14366010481959329.001", 14366010481959330, 14366010481959329.001f),
        ("1.8446744073709550592e19", 18446744073709551616.0, 1.8446744073709550592e19f),
        ("34104026114946.97070312501", 34104026114946.97070312501, 34104026114946.97070312501f),
        ("31198512218557602.055", 31198512218557604, 31198512218557602.055f),
        ("9.83190635224E-322", 9.83E-322, 0f),
        ("9007199254740993", 9007199254740992, 9007199254740992f),
        ("9007199254740993.0000000000000000000000000001", 9007199254740994, 9007199254740992f),
        ("9007199254740995", 9007199254740996, 9007199254740996f),
        ("2.4703282292062327E-324", 0, 0f),
        ("2.4703282292062328E-324", 5E-324, 0f),
        ("2.2250738585072011E-308", 2.225073858507201E-308, 0f),
        ("1.7976931348623157E+308", double.MaxValue, float.PositiveInfinity),
        ("16777217", 16777217, 16777216f),
        ("16777217.000000001", 16777217.000000001, 16777218f),
        ("16777219", 16777219, 16777220f),
        ("7.0064923216240853E-46", 7.0064923216240853E-46, 0f),
        ("7.0064923216240863E-46", 7.0064923216240863E-46, 1E-45f),
        ("3.4028235677973365E+38", 3.4028235677973365E+38, float.MaxValue),
        ("0.0000000000000000000000000000000000000000000000000001", 1E-52, 0f),
    ];

    [Fact]
    public void ANumberIsTheOneNearestToItsDigits()
    {
        AssertNearest([.. Nearest.Select(number => (number.Text, number.Double))], [.. Nearest.Select(number => (number.Text, number.Single)).Where(number => !float.IsInfinity(number.Single))]);

        foreach ((string text, double value, _) in Nearest)
        {
            Assert.Equal(Bits(value), Bits(Mapper<Dictionary<double, int>>.Map(Json.From($"{{\"{text}\":1}}")).Keys.Single()));
        }

        Assert.Equal(Power(65), Mapper<Numbers>.Map(new NumberTexts { Double = "36893488147419107328.0" }).Double);
        Assert.Equal(float.PositiveInfinity, Mapper<Numbers>.Map(new NumberTexts { Single = "3.4028235677973367E+38" }).Single);
        Assert.Equal(double.PositiveInfinity, Mapper<Numbers>.Map(new NumberTexts { Double = "1.7976931348623159E+308" }).Double);
    }

    /// <summary>
    /// The digits of the middle between two numbers read as the one whose last bit is zero, and those of a little more or
    /// less as the nearer one. The digits are made with whole numbers, and no parser says what is right.
    /// </summary>
    [Fact]
    public void TheMiddleBetweenTwoNumbersIsReadAsTheEvenOne()
    {
        Random random = new(20261225);
        List<(string, double)> doubles = [];
        List<(string, float)> singles = [];

        for (int i = 0; i < 4000; i++)
        {
            long mantissa = (1L << 52) + ((long)random.Next(1 << 26) << 26) + random.Next(1 << 26);
            int exponent = random.Next(-60, 20);
            string middle = Middle(mantissa, exponent);
            doubles.Add((middle, Scaled(mantissa + (mantissa & 1), exponent)));
            doubles.Add((More(middle), Scaled(mantissa + 1, exponent)));
            doubles.Add((Less(middle), Scaled(mantissa, exponent)));

            mantissa = (1L << 23) + random.Next(1 << 23);
            middle = Middle(mantissa, exponent);
            singles.Add((middle, (float)Scaled(mantissa + (mantissa & 1), exponent)));
            singles.Add((More(middle), (float)Scaled(mantissa + 1, exponent)));
            singles.Add((Less(middle), (float)Scaled(mantissa, exponent)));
        }

        AssertNearest(doubles, singles);

        static double Scaled(long mantissa, int exponent) => mantissa * Math.Pow(2, exponent);

        // (2 mantissa + 1) times 2 to the power of (exponent - 1), which is a whole number or ends in a five.
        static string Middle(long mantissa, int exponent)
        {
            BigInteger value = ((BigInteger)mantissa * 2) + 1;
            int places = Math.Max(1 - exponent, 0);
            value = places > 0 ? value * BigInteger.Pow(5, places) : value << (exponent - 1);
            string digits = value.ToString(Invariant).PadLeft(places + 1, '0');
            return places > 0 ? digits.Insert(digits.Length - places, ".") : digits;
        }

        static string More(string middle) => middle + (middle.Contains(".") ? "01" : ".01");

        static string Less(string middle)
            => middle.Contains(".") ? middle.Substring(0, middle.Length - 1) + "49" : (BigInteger.Parse(middle, Invariant) - 1).ToString(Invariant) + ".9";
    }

    /// <summary>Every way a text is read gives the same bits: a field of a file, a member that is text, and a number in JSON.</summary>
    private static void AssertNearest(List<(string Text, double Value)> doubles, List<(string Text, float Value)> singles)
    {
        long[] expected = [.. doubles.Select(number => Bits(number.Value))];
        string json = $"[{string.Join(",", doubles.Select(number => number.Text))}]";
        using JsonDocument document = JsonDocument.Parse(json);
        Assert.Equal(expected, Mapper<double>.MapAll(Csv.From(Stream("V\n" + string.Join("\n", doubles.Select(number => number.Text))))).Select(Bits));
        Assert.Equal(expected, doubles.Select(number => Bits(Mapper<Numbers>.Map(new NumberTexts { Double = number.Text }).Double)));
        Assert.Equal(expected, doubles.Select(number => Bits(Mapper<Numbers>.Map(new NumberTexts { Double = $" {number.Text} " }).Double)));
        Assert.Equal(expected, Mapper<List<double>>.Map(Json.From(json)).Select(Bits));
        Assert.Equal(expected, Mapper<List<double>>.Map(document.RootElement).Select(Bits));

        int[] narrow = [.. singles.Select(number => Bits(number.Value))];
        json = $"[{string.Join(",", singles.Select(number => number.Text))}]";
        using JsonDocument other = JsonDocument.Parse(json);
        Assert.Equal(narrow, Mapper<float>.MapAll(Csv.From(Stream("V\n" + string.Join("\n", singles.Select(number => number.Text))))).Select(Bits));
        Assert.Equal(narrow, singles.Select(number => Bits(Mapper<Numbers>.Map(new NumberTexts { Single = number.Text }).Single)));
        Assert.Equal(narrow, Mapper<List<float>>.Map(Json.From(json)).Select(Bits));
        Assert.Equal(narrow, Mapper<List<float>>.Map(other.RootElement).Select(Bits));
    }

    [Fact]
    public void ANegativeZeroInJsonKeepsItsSign()
    {
        Assert.Equal(long.MinValue, Bits(Mapper<double>.Map(Json.From("-0"))));
        Assert.Equal(int.MinValue, Bits(Mapper<float>.Map(Json.From("-0.0"))));
        using JsonDocument document = JsonDocument.Parse("-0");
        Assert.Equal(long.MinValue, Bits(Mapper<double>.Map(document.RootElement)));
    }

    private enum Reading
    {
        NaN,
        Positive,
        Negative,
    }

    // What .NET 8 reads for a double or float, with the number styles of the CSV getters and of a text mapped to a number.
    private static readonly (string Text, Reading Reading)[] Accepted =
    [
        ("nan", Reading.NaN), ("NaN", Reading.NaN), ("NAN", Reading.NaN), ("+NaN", Reading.NaN), ("-NaN", Reading.NaN), ("+nan", Reading.NaN),
        ("infinity", Reading.Positive), ("Infinity", Reading.Positive), ("INFINITY", Reading.Positive), ("+Infinity", Reading.Positive),
        ("+infinity", Reading.Positive), ("-Infinity", Reading.Negative), ("-infinity", Reading.Negative), ("-INFINITY", Reading.Negative),
        (" NaN ", Reading.NaN), ("Infinity ", Reading.Positive), ("\tNaN", Reading.NaN), ("  -Infinity", Reading.Negative), ("-NaN ", Reading.NaN),
    ];

    private static readonly string[] Refused =
    [
        "\u221E", "-\u221E", "+\u221E", "\u221E ", "- \u221E", "inf", "-inf", "Inf", "NaN1", "- Infinity", "(Infinity)", "+ NaN", "infinit",
        "\u2212Infinity", "\uFF0DInfinity", "+-Infinity", "--NaN", "NaN%", "Infinity.", "N aN",
    ];

    private static void AssertReading(Reading reading, double value)
    {
        switch (reading)
        {
            case Reading.NaN:
                Assert.True(double.IsNaN(value));
                break;
            case Reading.Positive:
                Assert.Equal(double.PositiveInfinity, value);
                break;
            default:
                Assert.Equal(double.NegativeInfinity, value);
                break;
        }
    }

    private static string Quoted(string text) => "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static MemoryStream Stream(string text) => new(new UTF8Encoding(false).GetBytes(text));

    [Fact]
    public void NaNAndInfinityAreReadFromCsvAsNet8ReadsThem()
    {
        foreach ((string text, Reading reading) in Accepted)
        {
            using (CsvReader reader = Csv.From(Stream("V\n" + Quoted(text) + "\n")).Open())
            {
                Assert.True(reader.Read());
                AssertReading(reading, reader.GetDouble(0));
                AssertReading(reading, reader.GetFloat(0));
            }

            string line = "Double,Single,Maybe\n" + Quoted(text) + "," + Quoted(text) + "," + Quoted(text) + "\n";
            Row row = Mapper<Row>.Stream(Csv.From(Stream(line))).Single();
            AssertReading(reading, row.Double);
            AssertReading(reading, row.Single);
            AssertReading(reading, row.Maybe!.Value);
        }

        foreach (string text in Refused)
        {
            using CsvReader reader = Csv.From(Stream("V\n" + Quoted(text) + "\n")).Open();
            Assert.True(reader.Read());
            Assert.Throws<FormatException>(() => reader.GetDouble(0));
            Assert.Throws<FormatException>(() => reader.GetFloat(0));

            string line = "Double,Single,Maybe\n1,1," + Quoted(text) + "\n";
            Assert.ThrowsAny<Exception>(() => Mapper<Row>.Stream(Csv.From(Stream(line))).ToList());
            line = "Double,Single,Maybe\n" + Quoted(text) + ",1,1\n";
            Assert.ThrowsAny<Exception>(() => Mapper<Row>.Stream(Csv.From(Stream(line))).ToList());
            line = "Double,Single,Maybe\n1," + Quoted(text) + ",1\n";
            Assert.ThrowsAny<Exception>(() => Mapper<Row>.Stream(Csv.From(Stream(line))).ToList());
        }
    }

    [Fact]
    public void NaNAndInfinityAreReadFromATextMemberAsNet8ReadsThem()
    {
        foreach ((string text, Reading reading) in Accepted)
        {
            Numbers numbers = Mapper<Numbers>.Map(new NumberTexts { Double = text, Single = text });
            AssertReading(reading, numbers.Double);
            AssertReading(reading, numbers.Single);
        }

        foreach (string text in Refused)
        {
            Assert.Throws<FormatException>(() => Mapper<Numbers>.Map(new NumberTexts { Double = text }));
            Assert.Throws<FormatException>(() => Mapper<Numbers>.Map(new NumberTexts { Single = text }));
        }
    }

    [Fact]
    public void ATextTooLargeForTheTypeIsInfinityAndNegativeZeroKeepsItsSign()
    {
        Numbers numbers = Mapper<Numbers>.Map(new NumberTexts { Double = "1e999", Single = "-3.5e38" });
        Assert.Equal(double.PositiveInfinity, numbers.Double);
        Assert.Equal(float.NegativeInfinity, numbers.Single);

        numbers = Mapper<Numbers>.Map(new NumberTexts { Double = "-0", Single = "-0.0" });
        Assert.Equal(long.MinValue, Bits(numbers.Double));
        Assert.Equal(int.MinValue, Bits(numbers.Single));
    }
}
