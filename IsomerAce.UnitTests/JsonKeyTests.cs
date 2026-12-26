using System.Data;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;
using JsonForm = IsomerAce.Json.JsonTarget;

/// <summary>Dictionaries whose keys are not strings, and numbers of any size, as JSON and back.</summary>
public sealed class JsonKeyTests
{
    public class Holder<T>
    {
        public T? V { get; set; }
    }

    public sealed record Place(int X, string Name);

    /// <summary>A key of a caller's class derived from one that is its text.</summary>
    public sealed class Link(string text) : Uri(text, UriKind.RelativeOrAbsolute);

    public enum Color { Red = 1, Green = 2 }

    /// <summary>Written as <paramref name="json"/>, alone and as a member, and read back from every input there is into the same entries.</summary>
    private static void Both<TKey>(string json, params TKey[] keys) where TKey : notnull
    {
        Dictionary<TKey, int> entries = [];

        foreach (TKey key in keys)
        {
            entries.Add(key, entries.Count + 1);
        }

        Assert.Equal(json, Mapper.Write(entries, Json.ToText()));
        Assert.Equal("{\"V\":" + json + "}", Mapper.Write(new Holder<Dictionary<TKey, int>> { V = entries }, Json.ToText()));
        Assert.Equal("[" + json + "]", Mapper.WriteAll(new object[] { entries }, Json.ToText()));

        string member = "{\"V\":" + json + "}";
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(json));
        using JsonDocument document = JsonDocument.Parse(member);

        Assert.Equal(entries, Mapper<Dictionary<TKey, int>>.Map(Json.From(json)));
        Assert.Equal(entries, Mapper<Dictionary<TKey, int>>.Map(Json.From(stream)));
        Assert.Equal(entries, Mapper<Dictionary<TKey, int>>.Map(document.RootElement.GetProperty("V")));
        Assert.Equal(entries, Mapper<Holder<Dictionary<TKey, int>>>.Map(Json.From(member))!.V);
        Assert.Equal(entries, Mapper<Holder<IDictionary<TKey, int>>>.Map(Json.From(member))!.V);
        Assert.Equal(entries, Mapper<Holder<IReadOnlyDictionary<TKey, int>>>.Map(document.RootElement).V);
        Assert.Equal(entries, Mapper<Dictionary<string, Dictionary<TKey, int>>>.Map(Json.From(member))!["V"]);
    }

    /// <summary>A key that a test converts, of its own as a conversion is registered for the process.</summary>
    public enum Grade { A = 1, B = 2 }

    [Fact]
    public void AKeyIsNamedByTheConversionOfTheCaller()
    {
        Mapper.AddConversion<Grade, string>(grade => "g" + (int)grade);
        Assert.Equal("""{"g2":"g1"}""", Mapper.Write(new Dictionary<Grade, Grade> { [Grade.B] = Grade.A }, Json.ToText()));
    }

    /// <summary>A target with a put of its own for a type, or a number for one, has said how a key is written: as a value.</summary>
    [Fact]
    public void AKeyThatATargetWritesItsOwnWayIsAValue()
    {
        Assert.Equal(
            $$"""[{"Key":"{{Guid.Empty:N}}","Value":"{{Guid.Empty:N}}"}]""",
            Mapper.Write(new Dictionary<Guid, Guid> { [Guid.Empty] = Guid.Empty }, Json.ToText(new ShortGuids())));
        Assert.Equal("""{"1":2}""", Mapper.Write(new Dictionary<int, int> { [1] = 2 }, Json.ToText(new ShortGuids())));
    }

    private sealed class ShortGuids : JsonForm
    {
        public ShortGuids()
        {
            Put<Guid>((writer, name, value) => writer.WriteString(name, value.ToString("N")));
            PutElement<Guid>((writer, value) => writer.WriteStringValue(value.ToString("N")));
        }
    }

    [Fact]
    public void KeysThatHaveATextAreNames()
    {
        Both("""{"1":1,"-2":2}""", 1, -2);
        Both("""{"1":1,"18446744073709551615":2}""", 1UL, ulong.MaxValue);
        Both<byte>("""{"1":1,"255":2}""", 1, 255);
        Both("""{"1.5":1,"-0.25":2}""", 1.5, -0.25);
        Both("""{"1.5":1}""", 1.5f);
        Both("""{"1.10":1,"-2":2}""", 1.10m, -2m);
        Both("""{"True":1,"False":2}""", true, false);
        Both("""{"a":1,"\u0022":2}""", 'a', '"');
        Both("""{"Red":1,"9":2}""", Color.Red, (Color)9);
        Both("""{"0f8fad5b-d9cb-469f-a165-70867728950e":1}""", Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"));
        Both("""{"2026-01-02T03:04:05Z":1,"2026-01-02T03:04:05.5":2}""",
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), new DateTime(2026, 1, 2, 3, 4, 5).AddMilliseconds(500));
        Both("""{"2026-01-02T03:04:05+02:00":1}""", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)));
        Both("""{"1.02:03:04":1}""", new TimeSpan(1, 2, 3, 4));
        Both("""{"http://example.com/a":1,"../b":2}""", new Uri("http://example.com/a"), new Uri("../b", UriKind.Relative));
        Both("""{"1.2":1}""", new Version(1, 2));
        Both("""{"10.0.0.1":1}""", IPAddress.Parse("10.0.0.1"));
        Both("""{"123456789012345678901234567890":1}""", BigInteger.Parse("123456789012345678901234567890", CultureInfo.InvariantCulture));
        Both("""{"-5":1}""", (nint)(-5));
#if NET
        Both("""{"2026-01-02":1}""", new DateOnly(2026, 1, 2));
        Both("""{"03:04:05":1}""", new TimeOnly(3, 4, 5));
        Both("""{"x":1}""", new Rune('x'));
        Both("""{"1.5":1}""", (Half)1.5);
        Both("""{"-5":1}""", (Int128)(-5));
#endif
    }

    [Fact]
    public void TheNamesAreThoseOfTheSerializer()
    {
        Same(new Dictionary<int, string?> { [1] = "a", [2] = null });
#if NET
        // The serializer of .NET Framework writes more digits than it takes to read the number back.
        Same(new Dictionary<double, int> { [2E+300] = 1, [0.1] = 2 });
#endif
        Same(new Dictionary<Color, int> { [Color.Green] = 1 });
        Same(new Dictionary<bool, int> { [true] = 1 });
        Same(new Dictionary<DateTimeOffset, int> { [new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(1))] = 1 });
        Same(new Dictionary<Guid, Place> { [Guid.Empty] = new Place(1, "a") });
        Same(new Dictionary<char, int> { ['<'] = 1 });

        static void Same<T>(T value) => Assert.Equal(JsonSerializer.Serialize(value), Mapper.Write(value, Json.ToText()));
    }

    [Fact]
    public void OtherKeysAreInAnArrayOfKeysAndValues()
    {
        Both("""[{"Key":{"X":1,"Name":"a"},"Value":1},{"Key":{"X":2,"Name":"b"},"Value":2}]""", new Place(1, "a"), new Place(2, "b"));
        Both("""[{"Key":{"Item1":1,"Item2":"a"},"Value":1}]""", (1, "a"));
        Both("""[{"Key":"a/b","Value":1}]""", new Link("a/b"));
        Both<Place>("[]");

        // Under the names of the web form too.
        Dictionary<Place, int> entries = new() { [new Place(1, "a")] = 5 };
        string json = Mapper.Write(entries, Json.ToText(JsonForm.Web));
        Assert.Equal("""[{"key":{"x":1,"name":"a"},"value":5}]""", json);
        Assert.Equal(entries, Mapper<Dictionary<Place, int>>.Map(Json.From(json)));
    }

    [Fact]
    public void KeysThatHaveATextAreReadFromAnArrayOfKeysAndValuesToo()
        => Assert.Equal(new Dictionary<int, string> { [1] = "a", [2] = "b" },
            Mapper<Dictionary<int, string>>.Map(Json.From("""[{"Key":1,"Value":"a"},{"Key":2,"Value":"b"}]""")));

    [Fact]
    public void AKeyThatIsNoneIsNamed()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Dictionary<int, int>>.Map(Json.From("""{"1":1,"x":2}""")));
        Assert.Contains("The key 'x' could not be read as Int32: ", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Dictionary<int, int>>.Map(Json.From("""{"1":1,"2":"a"}""")));
        Assert.Contains("The entry '2' could not be read as Int32: ", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Dictionary<int, int>>.Map(Json.From("""[{"Key":1,"Value":1},{"Key":"x","Value":2}]""")));
        Assert.Contains("The entries could not be read: A key could not be read: The JSON could not be read into Int32: ", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Dictionary<int, int>>.Map(Json.From("""[{"Key":1,"Value":1},{"Value":2}]""")));
        Assert.Contains("The entries could not be read: An entry is a JSON object with a 'key', and this is one without.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Dictionary<Place, int>>.Map(Json.From("""{"a":1}""")));
        Assert.Contains("A JSON array of keys and values is wanted, and this is a JSON object.", error.Message);
    }

    [Fact]
    public void NumbersOfAnySizeAreNumbers()
    {
        foreach (string digits in (string[])["0", "5", "-123456789012345678901234567890", new string('9', 400)])
        {
            Number(BigInteger.Parse(digits, CultureInfo.InvariantCulture), digits);
        }

        Number((nint)(-5), "-5");
        Number((nuint)5, "5");
        Number(IntPtr.Size == 8 ? new IntPtr(long.MinValue) : new IntPtr(int.MinValue), IntPtr.Size == 8 ? "-9223372036854775808" : "-2147483648");
        Number(UIntPtr.Size == 8 ? new UIntPtr(ulong.MaxValue) : new UIntPtr(uint.MaxValue), UIntPtr.Size == 8 ? "18446744073709551615" : "4294967295");

        static void Number<T>(T value, string json) where T : struct
        {
            Assert.Equal(json, Mapper.Write(value, Json.ToText()));
            Assert.Equal("[" + json + "]", Mapper.WriteAll(new[] { value }, Json.ToText()));
            Assert.Equal("[" + json + "]", Mapper.WriteAll(new object[] { value }, Json.ToText()));
            Assert.Equal("{\"V\":" + json + "}", Mapper.Write(new Holder<T> { V = value }, Json.ToText()));
            Assert.Equal("{\"V\":" + json + "}", Mapper.Write(new Holder<T?> { V = value }, Json.ToText()));
            Assert.Equal("{\"V\":null}", Mapper.Write(new Holder<T?>(), Json.ToText()));

            Assert.Equal(value, Mapper<T>.Map(Json.From(json)));
            Assert.Equal(value, Mapper<Holder<T>>.Map(Json.From("{\"V\":" + json + "}"))!.V);
            Assert.Equal(value, Mapper<Holder<T?>>.Map(Json.From("{\"V\":" + json + "}"))!.V);
            Assert.Equal([value], Mapper<List<T>>.Map(Json.From("[" + json + "]"))!);
        }
    }

    /// <summary>What a target derived from <see cref="JsonForm"/> says about these types comes before what it is derived from says.</summary>
    private sealed class LargeAsText : JsonForm
    {
        public LargeAsText()
        {
            Put(static type => type == typeof(BigInteger) ? (Action<Utf8JsonWriter, JsonEncodedText, BigInteger>)((writer, name, value) => writer.WriteString(name, value.ToString(CultureInfo.InvariantCulture))) : null);
        }
    }

    [Fact]
    public void APutOfADerivedTargetComesFirst()
        => Assert.Equal("""{"V":"5"}""", Mapper.Write(new Holder<BigInteger> { V = 5 }, Json.ToText(new LargeAsText())));
}
