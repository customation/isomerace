using IsomerAce.Data;
using System.Globalization;
using System.Text;

namespace IsomerAce.UnitTests;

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
