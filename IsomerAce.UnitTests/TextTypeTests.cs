using System.Data;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Text;
using System.Text.Json;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;

/// <summary>
/// The types that are their text (an address, a version, a rune, ...): made from text wherever a source has text, and
/// written as text and read back by JSON, without a conversion of the caller's.
/// </summary>
[Collection("JsonElementRegistration")]
public sealed class TextTypeTests
{
    /// <summary>A type that formats itself and is read from text by its own Parse.</summary>
    public readonly struct Ratio(int part, int whole) : IFormattable, IEquatable<Ratio>
#if NET
        , IParsable<Ratio>
#endif
    {
        public int Part { get; } = part;

        public int Whole { get; } = whole;

        public bool Equals(Ratio other) => Part == other.Part && Whole == other.Whole;

        public string ToString(string? format, IFormatProvider? formatProvider)
            => Part.ToString(formatProvider) + ":" + Whole.ToString(formatProvider);

        public static Ratio Parse(string s, IFormatProvider? provider)
            => s.Split(':') is [string part, string whole]
                ? new Ratio(int.Parse(part, provider), int.Parse(whole, provider))
                : throw new FormatException($"'{s}' is no ratio.");

        public static bool TryParse(string? s, IFormatProvider? provider, out Ratio result) => throw new NotSupportedException();
    }

    public class Texts
    {
        public Uri? Link { get; set; }
        public Uri? Path { get; set; }
        public Version? Version { get; set; }
        public IPAddress? Host { get; set; }
        public BigInteger Big { get; set; }
        public BigInteger? Bigger { get; set; }
        public Ratio Ratio { get; set; }
        public Ratio? Other { get; set; }
    }

    public class Strings
    {
        public string? Link { get; set; } = "http://Example.com/a b";
        public string? Path { get; set; } = "../b?c=%41";
        public string? Version { get; set; } = "1.2.3";
        public string? Host { get; set; } = "::1";
        public string? Big { get; set; } = "-123456789012345678901234567890";
        public string? Bigger { get; set; } = "5";
        public string? Ratio { get; set; } = "3:4";
        public string? Other { get; set; } = "5:6";
    }

    private static readonly Dictionary<string, object?> Values
        = typeof(Strings).GetProperties().ToDictionary(property => property.Name, property => (object?)property.GetValue(new Strings()));

    private static DataTable Table(Dictionary<string, object?> values)
    {
        DataTable table = new();

        foreach (string name in values.Keys)
        {
            table.Columns.Add(name, typeof(string));
        }

        table.Rows.Add([.. values.Values]);
        return table;
    }

    private static MemoryStream Stream(string text) => new(Encoding.UTF8.GetBytes(text));

    private static void Check(Texts texts)
    {
        Assert.Equal("http://Example.com/a b", texts.Link!.OriginalString);
        Assert.True(texts.Link.IsAbsoluteUri);
        Assert.Equal("../b?c=%41", texts.Path!.OriginalString);
        Assert.False(texts.Path.IsAbsoluteUri);
        Assert.Equal(new Version(1, 2, 3), texts.Version);
        Assert.Equal(IPAddress.IPv6Loopback, texts.Host);
        Assert.Equal(BigInteger.Parse("-123456789012345678901234567890", CultureInfo.InvariantCulture), texts.Big);
        Assert.Equal(new BigInteger(5), texts.Bigger);
        Assert.Equal(new Ratio(3, 4), texts.Ratio);
        Assert.Equal(new Ratio(5, 6), texts.Other);
    }

    [Fact]
    public void EverySourceOfTextMakesThem()
    {
        using DataTable table = Table(Values);
        using IDataReader reader = table.CreateDataReader();
        using MemoryStream csv = Stream(Mapper.WriteAll(table, Csv.ToText()));

        Check(Assert.Single(Mapper<Texts>.MapAll(reader)));
        Check(Mapper<Texts>.Map(table.Rows[0]));
        Check(Assert.Single(Mapper<Texts>.MapAll(Csv.From(csv))));
        Check(Mapper<Texts>.Map(Values));
        Check(Mapper<Texts>.Map(Values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value)));
        Check(Mapper<Texts>.Map(new Strings()));
        Check(Mapper<Texts>.Map(new Strings(), new Texts()));
    }

    [Fact]
    public void ARuneIsOneScalarValue()
    {
        Assert.Equal((new Rune('x'), (Rune?)new Rune(0x1F600)), Read("x", "\U0001F600"));
        Assert.Equal((new Rune('x'), (Rune?)null), Read("x", null));

        foreach (string wrong in (string[])["ab", "", "\ud83d", "a\u0301"])
        {
            DataException error = Assert.Throws<DataException>(() => Read(wrong, null));
            Assert.Equal($"Column 'Letter' (String) could not be read into Glyphs.Letter (Rune): '{wrong}' is not one Unicode scalar value.", error.Message);
        }

        static (Rune, Rune?) Read(string letter, string? mark)
        {
            using DataTable table = Table(new() { ["Letter"] = letter, ["Mark"] = mark });
            Glyphs read = Mapper<Glyphs>.Map(table.Rows[0]);
            return (read.Letter, read.Mark);
        }
    }

    internal class Glyphs
    {
        public Rune Letter { get; set; }
        public Rune? Mark { get; set; }
    }

    [Theory]
    [InlineData("Link", "http://", "Texts.Link (Uri)")]
    [InlineData("Version", "x.y", "Texts.Version (Version)")]
    [InlineData("Host", "300.1.1.1.1", "Texts.Host (IPAddress)")]
    [InlineData("Big", "1.5", "Texts.Big (BigInteger)")]
    [InlineData("Ratio", "1", "Texts.Ratio (Ratio)")]
    public void TextThatIsNoneNamesTheColumnAndTheMember(string column, string text, string member)
    {
        using DataTable table = Table(new() { [column] = text });
        Assert.StartsWith($"Column '{column}' (String) could not be read into {member}: ", Assert.Throws<DataException>(() => Mapper<Texts>.Map(table.Rows[0])).Message);

        using MemoryStream csv = Stream(column + "\n" + text + "\n");
        Assert.StartsWith($"Column '{column}' (String) could not be read into {member}: ", Assert.Throws<DataException>(() => Mapper<Texts>.MapAll(Csv.From(csv))).Message);
    }

    [Fact]
    public void TheyAreReadInTheInvariantCulture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = culture;
            Assert.Equal(new BigInteger(-5), Mapper<BigInteger>.Map("-5"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void OneOfThemIsTheFirstColumnOfARow()
    {
        using DataTable table = Table(new() { ["A"] = "1.2", ["Major"] = "9" });

        Assert.Equal([new Version(1, 2)], Mapper<Version>.MapAll(table));
        Assert.Equal([new Uri("1.2", UriKind.Relative)], Mapper<Uri>.MapAll(table));
        Assert.Equal(new Version(1, 2), Mapper<Version>.Map("1.2"));
        Assert.Equal([IPAddress.Loopback], Mapper<IPAddress>.MapAll(new[] { "127.0.0.1" }));

        using DataTable numbers = Table(new() { ["A"] = "7" });
        Assert.Equal([new BigInteger(7)], Mapper<BigInteger>.MapAll(numbers));
        Assert.Equal([(BigInteger?)7], Mapper<BigInteger?>.MapAll(numbers));
    }

    private sealed class Own(string text) : Uri(text, UriKind.RelativeOrAbsolute);

    private sealed class OwnHolder
    {
        public Own? Link { get; set; }
    }

    [Fact]
    public void AConversionOfTheCallersComesFirst()
    {
        Mapper.AddConversion<string, Own>(static text => new Own("own/" + text));
        using DataTable table = Table(new() { ["Link"] = "a" });

        Assert.Equal("own/a", Mapper<OwnHolder>.Map(table.Rows[0]).Link!.OriginalString);
    }

    // ---- JSON ----

    public class Link(string text) : Uri(text, UriKind.RelativeOrAbsolute);

    public class Holder<T>
    {
        public T? V { get; set; }
    }

    public class ObjectHolder
    {
        public object? V { get; set; }
    }

    /// <summary>A value in every place JSON has one, and read back where it is of the type itself.</summary>
    private static void InJson<T>(T value, string json, bool read = true)
    {
        Assert.Equal(json, Mapper.Write(value, Json.ToText()));
        Assert.Equal("{\"V\":" + json + "}", Mapper.Write(new Holder<T> { V = value }, Json.ToText()));
        Assert.Equal("{\"V\":" + json + "}", Mapper.Write(new ObjectHolder { V = value }, Json.ToText()));
        Assert.Equal("{\"k\":" + json + "}", Mapper.Write(new Dictionary<string, T> { ["k"] = value }, Json.ToText()));
        Assert.Equal("{\"k\":" + json + "}", Mapper.Write(new Dictionary<string, object?> { ["k"] = value }, Json.ToText()));
        Assert.Equal("[" + json + "]", Mapper.Write(new List<T> { value }, Json.ToText()));
        Assert.Equal("[" + json + "]", Mapper.WriteAll(new object?[] { value }, Json.ToText()));

        if (!read)
        {
            return;
        }

        string all = "{\"V\":" + json + "}";
        using JsonDocument document = JsonDocument.Parse(all);

        Assert.Equal(value, Mapper<T>.Map(Json.From(json)));
        Assert.Equal(value, Mapper<Holder<T>>.Map(Json.From(all))!.V);
        Assert.Equal(value, Mapper<Holder<T>>.Map(document.RootElement).V);
        Assert.Equal(value, Mapper<T>.Map(document.RootElement.GetProperty("V")));
        Assert.Equal(value, Mapper<Dictionary<string, T>>.Map(Json.From(all))!["V"]);
        Assert.Equal([value], Mapper<List<T>>.Map(Json.From("[" + json + "]"))!);
    }

    [Fact]
    public void JsonWritesThemAsTheirTextAndReadsThemBack()
    {
        InJson(new Uri("http://example.com/a?b=1"), "\"http://example.com/a?b=1\"");
        InJson(new Uri("../a", UriKind.Relative), "\"../a\"");
        InJson(new Version(1, 2, 3, 4), "\"1.2.3.4\"");
        InJson(IPAddress.Parse("10.0.0.1"), "\"10.0.0.1\"");
        InJson(IPAddress.IPv6Loopback, "\"::1\"");
        InJson(IPAddress.Loopback, "\"127.0.0.1\"");
        InJson(new Rune('x'), "\"x\"");

        // What derives from one is its text, and is read through its constructor that takes it.
        InJson(new Link("../a"), "\"../a\"");
#if NET
        InJson(new Rune(0x1F600), "\"\\uD83D\\uDE00\"");
        InJson((Rune?)new Rune('x'), "\"x\"");
        InJson(new IPNetwork(IPAddress.Parse("10.0.0.0"), 8), "{\"BaseAddress\":\"10.0.0.0\",\"PrefixLength\":8}");
#endif
    }

    public class Tag(string text) : Uri(text, UriKind.RelativeOrAbsolute);

    [Fact]
    public void JsonTakesAConversionOfTheCallersBeforeTheText()
    {
        Mapper.AddConversion<Tag, string>(static tag => "tag:" + tag.OriginalString);
        Mapper.AddConversion<string, Tag>(static text => new Tag("read/" + text));
        Tag tag = new("a");

        InJson(tag, "\"tag:a\"", read: false);
        Assert.Equal("read/a", Mapper<Holder<Tag>>.Map(Json.From("{\"V\":\"a\"}"))!.V!.OriginalString);
        Assert.Equal("read/a", Mapper<List<Tag>>.Map(Json.From("[\"a\"]"))![0].OriginalString);
        Assert.Equal("read/a", Mapper<Dictionary<string, Tag>>.Map(Json.From("{\"k\":\"a\"}"))!["k"].OriginalString);

        using MemoryStream stream = new([(byte)'[', (byte)'"', (byte)'a', (byte)'"', (byte)']']);
        Assert.Equal("read/a", Assert.Single(Mapper<Tag>.MapAll(Json.From(stream))).OriginalString);
    }

    /// <summary>In a copy of the library of its own: an address and a rune are converted for the whole process.</summary>
    [Fact]
    public void JsonTakesAConversionOfTheCallersForATypeOfTheFrameworkToo()
    {
        System.Reflection.Assembly library = CsvWritingKit.AnotherLibrary();
        AddConversion<IPAddress, string>(address => "ip:" + address);
        AddConversion<string, IPAddress>(text => IPAddress.Parse(text.Substring(3)));
        AddConversion<Rune, int>(rune => rune.Value);
        AddConversion<JsonElement, Rune>(element => new Rune(element.GetInt32()));

        Assert.Equal("{\"V\":\"ip:1.2.3.4\"}", Write(new Holder<IPAddress> { V = IPAddress.Parse("1.2.3.4") }));
        Assert.Equal("[\"ip:1.2.3.4\"]", Write(new List<IPAddress> { IPAddress.Parse("1.2.3.4") }));
        Assert.Equal("{\"V\":\"ip:1.2.3.4\"}", Write(new ObjectHolder { V = IPAddress.Parse("1.2.3.4") }));
        Assert.Equal("{\"V\":113}", Write(new Holder<Rune> { V = new Rune('q') }));
        Assert.Equal(IPAddress.Parse("1.2.3.4"), Read<Holder<IPAddress>>("{\"V\":\"ip:1.2.3.4\"}").V);
        Assert.Equal(new Rune('q'), Read<Holder<Rune>>("{\"V\":113}").V);

        // A key is written and read as the value is: by its name where that is a text, else in an array of keys and values.
        IPAddress address = IPAddress.Parse("1.2.3.4");
        Assert.Equal("{\"ip:1.2.3.4\":\"ip:1.2.3.4\"}", Write(new Dictionary<IPAddress, IPAddress> { [address] = address }));
        Assert.Equal("[{\"Key\":113,\"Value\":1}]", Write(new Dictionary<Rune, int> { [new Rune('q')] = 1 }));
        Assert.Equal([address], Read<Dictionary<IPAddress, IPAddress>>("{\"ip:1.2.3.4\":\"ip:1.2.3.4\"}").Keys);
        Assert.Equal([address], Read<Dictionary<IPAddress, int>>("[{\"Key\":\"ip:1.2.3.4\",\"Value\":1}]").Keys);
        Assert.Equal([new Rune('q')], Read<Dictionary<Rune, int>>("[{\"Key\":113,\"Value\":1}]").Keys);

        void AddConversion<TFrom, TTo>(Func<TFrom, TTo> convert)
            => library.GetType("IsomerAce.Mapper", throwOnError: true)!.GetMethods()
                .Single(method => method.Name == "AddConversion" && method.GetGenericArguments().Length == 2)
                .MakeGenericMethod(typeof(TFrom), typeof(TTo)).Invoke(null, [convert]);

        string Write<T>(T value)
        {
            object output = JsonMethod("ToText").Invoke(null, new object?[JsonMethod("ToText").GetParameters().Length])!;
            return (string)library.GetType("IsomerAce.Mapper", throwOnError: true)!.GetMethod("Write")!
                .MakeGenericMethod(typeof(T), typeof(string)).Invoke(null, [value, output])!;
        }

        T Read<T>(string json)
        {
            System.Reflection.MethodInfo from = library.GetType("IsomerAce.Json.Json", throwOnError: true)!.GetMethods()
                .First(method => method.Name == "From" && method.GetParameters()[0].ParameterType == typeof(string));
            object input = from.Invoke(null, [json, .. new object?[from.GetParameters().Length - 1]])!;
            return (T)library.GetType("IsomerAce.Mapper`1", throwOnError: true)!.MakeGenericType(typeof(T)).GetMethods()
                .Single(method => method.Name == "Map" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1)
                .MakeGenericMethod(input.GetType()).Invoke(null, [input])!;
        }

        System.Reflection.MethodInfo JsonMethod(string name)
            => library.GetType("IsomerAce.Json.Json", throwOnError: true)!.GetMethods().First(method => method.Name == name);
    }

    [Fact]
    public void JsonHasADateATimeAndANumberOfTheRuntimeAsOneValue()
    {
        InJson(new DateOnly(2026, 1, 2), "\"2026-01-02\"");
        InJson(new TimeOnly(new DateTime(2026, 1, 2, 3, 4, 5).TimeOfDay.Ticks), "\"03:04:05\"");
        InJson(new TimeOnly(new DateTime(2026, 1, 2, 3, 4, 5, 678).TimeOfDay.Ticks), "\"03:04:05.6780000\"");
        InJson((Half)1.5, "1.5");
        InJson(Int128.Parse("-170141183460469231731687303715884105728", NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), "-170141183460469231731687303715884105728");
        Assert.ThrowsAny<Exception>(() => Mapper.Write(new Holder<Half> { V = (Half)double.NaN }, Json.ToText()));
        Assert.Throws<DataException>(() => Mapper<Holder<Half>>.Map(Json.From("{\"V\":70000}")));
        Assert.Throws<DataException>(() => Mapper<Holder<DateOnly>>.Map(Json.From("{\"V\":\"2026-1-2x\"}")));
    }

    [Fact]
    public void ADateAndATimeOfTheRuntimeAreTheOneColumnOfARow()
    {
        using DataTable date = Table(new() { ["A"] = "2026-01-02" });
        Assert.Equal([new DateOnly(2026, 1, 2)], Mapper<DateOnly>.MapAll(date));
        Assert.Equal([(DateOnly?)new DateOnly(2026, 1, 2)], Mapper<DateOnly?>.MapAll(date));
        using DataTable time = Table(new() { ["A"] = "03:04" });
        Assert.Equal(new TimeOnly(new TimeSpan(3, 4, 0).Ticks).Ticks, Assert.Single(Mapper<TimeOnly>.MapAll(time)).Ticks);
    }

    [Fact]
    public void JsonWritesATypeThatFormatsItselfAsTheObjectItIsAndReadsItBack()
    {
        InJson(new Ratio(3, 4), "{\"Part\":3,\"Whole\":4}");
#if NET
        Assert.Equal(JsonSerializer.Serialize(new Ratio(3, 4)), Mapper.Write(new Ratio(3, 4), Json.ToText()));
#endif
    }

    [Fact]
    public void JsonTextThatIsNoneNamesThePropertyAndTheMember()
    {
        foreach (string text in (string[])["\"300.1.1.1.1\"", "5", "{}"])
        {
            DataException error = Assert.Throws<DataException>(() => Mapper<Holder<IPAddress>>.Map(Json.From("{\"V\":" + text + "}")));
            Assert.StartsWith("Property 'v' could not be read into Holder`1.V (IPAddress): ", error.Message);
        }

        Assert.Contains("'ab' is not one Unicode scalar value.", Assert.Throws<DataException>(() => Mapper<Holder<Rune>>.Map(Json.From("{\"V\":\"ab\"}"))).Message);
        Assert.Null(Mapper<Holder<IPAddress>>.Map(Json.From("{\"V\":null}"))!.V);
    }
}
