using System.Data;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>What the library's JSON source does with JSON that cannot be read as what a member is.</summary>
public sealed class JsonReadingFailureTests
{
    private static readonly JsonSource Source = new();

    public enum Color
    {
        Red = 1,
        Green = 2,
    }

    public sealed class Scalars
    {
        public bool Flag { get; set; }

        public byte Byte { get; set; }

        public sbyte SByte { get; set; }

        public short Short { get; set; }

        public ushort UShort { get; set; }

        public int Int { get; set; }

        public uint UInt { get; set; }

        public long Long { get; set; }

        public ulong ULong { get; set; }

        public float Float { get; set; }

        public double Double { get; set; }

        public decimal Decimal { get; set; }

        public string? Text { get; set; }

        public char Char { get; set; }

        public Guid Guid { get; set; }

        public DateTime DateTime { get; set; }

        public DateTimeOffset DateTimeOffset { get; set; }

        public TimeSpan TimeSpan { get; set; }

        public byte[]? Bytes { get; set; }

        public Uri? Uri { get; set; }

        public Version? Version { get; set; }

#if NET
        public DateOnly DateOnly { get; set; }

        public TimeOnly TimeOnly { get; set; }
#endif

        public Color Color { get; set; }

        public List<int> List { get; set; } = [];

        public Dictionary<string, int> Dictionary { get; set; } = [];

        public Inner? Inner { get; set; }
    }

    public sealed class Inner
    {
        public int Number { get; set; }
    }

    public sealed class Outer
    {
        public Inner? Inner { get; set; }

        public List<Inner> Inners { get; set; } = [];
    }

    /// <summary>The message a failed member has up to the reason the value could not be read.</summary>
    private static string Failure(string json)
    {
        DataException failure = Assert.Throws<DataException>(() => Source.Read<Scalars>(json));
        return failure.Message;
    }

    [Theory]
    [InlineData("flag", "\"yes\"", "Flag (Boolean)")]
    [InlineData("flag", "1", "Flag (Boolean)")]
    [InlineData("byte", "256", "Byte (Byte)")]
    [InlineData("byte", "-1", "Byte (Byte)")]
    [InlineData("byte", "\"1\"", "Byte (Byte)")]
    [InlineData("sByte", "128", "SByte (SByte)")]
    [InlineData("short", "32768", "Short (Int16)")]
    [InlineData("short", "1.5", "Short (Int16)")]
    [InlineData("uShort", "-1", "UShort (UInt16)")]
    [InlineData("int", "2147483648", "Int (Int32)")]
    [InlineData("int", "\"5\"", "Int (Int32)")]
    [InlineData("int", "true", "Int (Int32)")]
    [InlineData("int", "{}", "Int (Int32)")]
    [InlineData("int", "[1]", "Int (Int32)")]
    [InlineData("uInt", "4294967296", "UInt (UInt32)")]
    [InlineData("long", "9223372036854775808", "Long (Int64)")]
    [InlineData("long", "\"x\"", "Long (Int64)")]
    [InlineData("uLong", "18446744073709551616", "ULong (UInt64)")]
    [InlineData("float", "\"1.5\"", "Float (Single)")]
    [InlineData("double", "\"1.5\"", "Double (Double)")]
    [InlineData("double", "false", "Double (Double)")]
    [InlineData("decimal", "1e100", "Decimal (Decimal)")]
    [InlineData("decimal", "\"1\"", "Decimal (Decimal)")]
    [InlineData("text", "5", "Text (String)")]
    [InlineData("text", "true", "Text (String)")]
    [InlineData("text", "{}", "Text (String)")]
    [InlineData("char", "\"ab\"", "Char (Char)")]
    [InlineData("char", "\"\"", "Char (Char)")]
    [InlineData("char", "5", "Char (Char)")]
    [InlineData("guid", "\"not a guid\"", "Guid (Guid)")]
    [InlineData("guid", "5", "Guid (Guid)")]
    [InlineData("dateTime", "\"yesterday\"", "DateTime (DateTime)")]
    [InlineData("dateTime", "\"2026-13-45T00:00:00\"", "DateTime (DateTime)")]
    [InlineData("dateTime", "5", "DateTime (DateTime)")]
    [InlineData("dateTimeOffset", "\"yesterday\"", "DateTimeOffset (DateTimeOffset)")]
    [InlineData("timeSpan", "\"soon\"", "TimeSpan (TimeSpan)")]
    [InlineData("timeSpan", "5", "TimeSpan (TimeSpan)")]
    [InlineData("bytes", "\"not base64!\"", "Bytes (Byte[])")]
    [InlineData("bytes", "[1,2]", "Bytes (Byte[])")]
    [InlineData("uri", "5", "Uri (Uri)")]
    [InlineData("uri", "\"http://\"", "Uri (Uri)")]
    [InlineData("version", "\"one\"", "Version (Version)")]
    [InlineData("version", "5", "Version (Version)")]
#if NET
    [InlineData("dateOnly", "\"2026-02-30\"", "DateOnly (DateOnly)")]
    [InlineData("dateOnly", "\"2026-01-01T00:00:00\"", "DateOnly (DateOnly)")]
    [InlineData("timeOnly", "\"25:00:00\"", "TimeOnly (TimeOnly)")]
    [InlineData("timeOnly", "\"12\"", "TimeOnly (TimeOnly)")]
#endif
    [InlineData("list", "5", "List (List`1)")]
    [InlineData("list", "{}", "List (List`1)")]
    [InlineData("dictionary", "[1]", "Dictionary (Dictionary`2)")]
    [InlineData("dictionary", "5", "Dictionary (Dictionary`2)")]
    public void AValueThatCannotBeReadAsTheMembersTypeNamesThePropertyAndTheMember(string property, string value, string member)
    {
        string message = Failure($$"""{"{{property}}":{{value}}}""");

        Assert.StartsWith($"Property '{property}' could not be read into Scalars.{member}: ", message);
    }

    [Theory]
    [InlineData("\"purple\"", "'purple' is not the name of a member of Color.")]
    [InlineData("\"\"", "'' is not the name of a member of Color.")]
    [InlineData("\"1\"", "'1' is a number written as text. Give Color as a JSON number, or by the name of a member.")]
    [InlineData("\" 2\"", "' 2' is a number written as text. Give Color as a JSON number, or by the name of a member.")]
    [InlineData("\"-1\"", "'-1' is a number written as text. Give Color as a JSON number, or by the name of a member.")]
    [InlineData("\"Red, 2\"", "'Red, 2' is a number written as text. Give Color as a JSON number, or by the name of a member.")]
    [InlineData("true", "Color is read from a JSON number or a JSON string, and this is a JSON true.")]
    [InlineData("[1]", "Color is read from a JSON number or a JSON string, and this is a JSON array.")]
    [InlineData("{}", "Color is read from a JSON number or a JSON string, and this is a JSON object.")]
    [InlineData("1.5", null)]
    [InlineData("3000000000", null)]
    public void AnEnumThatIsNeitherANumberNorAKnownNameNamesThePropertyAndTheMember(string value, string? reason)
    {
        string message = Failure($$"""{"color":{{value}}}""");

        Assert.StartsWith("Property 'color' could not be read into Scalars.Color (Color): ", message);

        if (reason != null)
        {
            Assert.EndsWith(": " + reason, message);
        }
    }

    [Fact]
    public void ADecisivePartOfTheMessageSaysWhatWasWrong()
    {
        Assert.EndsWith(
            "The requested operation requires an element of type 'Number', but the target element has type 'String'.",
            Failure("""{"int":"5"}"""));
        Assert.EndsWith(
            "The requested operation requires an element of type 'String', but the target element has type 'Number'.",
            Failure("""{"text":5}"""));
        Assert.EndsWith(
            "A char is read from a JSON string of one character, and this one has 2.",
            Failure("""{"char":"ab"}"""));
    }

    [Fact]
    public void TheJsonExceptionIsTheInnerExceptionOfTheFailure()
    {
        DataException failure = Assert.Throws<DataException>(() => Source.Read<Scalars>("""{"int":"5"}"""));

        Assert.IsType<InvalidOperationException>(failure.InnerException);
    }

    [Fact]
    public void AnEntryOfADictionaryThatCannotBeReadNamesTheKey()
    {
        string message = Failure("""{"dictionary":{"a":1,"b":"x"}}""");

        Assert.StartsWith("Property 'dictionary' could not be read into Scalars.Dictionary (Dictionary`2): The entry 'b' could not be read as Int32: ", message);
    }

    [Fact]
    public void AnElementOfAnArrayThatCannotBeReadNamesTheElementsOwnValue()
    {
        DataException failure = Assert.Throws<DataException>(() => Source.Read<Outer>("""{"inners":[{"number":1},{"number":"x"}]}"""));

        Assert.StartsWith("Property 'number' could not be read into Inner.Number (Int32): ", failure.Message);
    }

    [Fact]
    public void AFailureInANestedObjectNamesTheInnermostPropertyOnce()
    {
        DataException failure = Assert.Throws<DataException>(() => Source.Read<Outer>("""{"inner":{"number":"x"}}"""));

        Assert.StartsWith("Property 'number' could not be read into Inner.Number (Int32): ", failure.Message);
        Assert.IsType<InvalidOperationException>(failure.InnerException);
    }

    [Fact]
    public void AValueThatIsNotAnObjectWhereAnObjectIsWantedIsRefused()
    {
        DataException failure = Assert.Throws<DataException>(() => Source.Read<Scalars>("""{"inner":5}"""));

        Assert.Contains("A JSON object is wanted, and this is a JSON number.", failure.Message);
    }

    [Fact]
    public void ARootOfTheWrongKindFails()
    {
        Assert.Throws<DataException>(() => Source.Read<int>("\"x\""));
        Assert.Throws<DataException>(() => Source.Read<bool>("1"));
        Assert.Throws<DataException>(() => Source.Read<List<int>>("5"));
    }

    [Fact]
    public void MalformedJsonIsAJsonExceptionAsSystemTextJsonGivesIt()
    {
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("{"));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("""{"int":}"""));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>(""));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("{} x"));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("{} {}"));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("""{"a":1,}"""));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("{\"a\":1} // c"));
    }

    [Fact]
    public void MalformedBytesAreAJsonExceptionToo()
    {
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("{"u8));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>("{} {}"u8));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>(""u8));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>(new MemoryStream("{"u8.ToArray())));
        Assert.ThrowsAny<JsonException>(() => Source.Read<Scalars>(new MemoryStream()));
    }

    [Fact]
    public void ANullRootGivesDefault()
    {
        Assert.Null(Source.Read<Scalars>("null"));
        Assert.Null(Source.Read<Scalars>("null"u8));
        Assert.Null(Source.Read<Scalars>(new MemoryStream("null"u8.ToArray())));
        Assert.Equal(0, Source.Read<int>("null"));
        Assert.Null(Source.Read<int?>("null"));
        Assert.Null(Source.Read<List<int>>("null"));
        Assert.Null(Source.Read<string>("null"));
        Assert.Equal(default, Source.Read<JsonElement>("null"));
    }

    [Fact]
    public void ANullArgumentIsAnArgumentNullException()
    {
        Assert.Equal("json", Assert.Throws<ArgumentNullException>(() => Source.Read<int>((string)null!)).ParamName);
        Assert.Equal("utf8", Assert.Throws<ArgumentNullException>(() => Source.Read<int>((Stream)null!)).ParamName);
        Assert.Equal("json", Assert.Throws<ArgumentNullException>(() => Source.ReadAll<int>((string)null!)).ParamName);
        Assert.Equal("utf8", Assert.Throws<ArgumentNullException>(() => Source.ReadAll<int>((Stream)null!)).ParamName);
        Assert.Equal("utf8", Assert.Throws<ArgumentNullException>(() => Source.ReadAllAsync<int>(null!)).ParamName);
        Assert.Equal("json", Assert.Throws<ArgumentNullException>(() => Json.ReadAll<int>((string)null!)).ParamName);
    }

    [Fact]
    public void ATypeThatCannotBeBuiltFromTheSourceIsFoundWhenTheMethodIsMade()
    {
        Assert.Throws<InvalidOperationException>(() => Source.Read<NoWayIn>("{}"));
        Assert.Throws<InvalidOperationException>(() => Source.ReadAll<NoWayIn>("[]"));
        Assert.Throws<InvalidOperationException>(() => Source.ReadAll<NoWayIn>(new MemoryStream("[]"u8.ToArray())));
        Assert.Throws<InvalidOperationException>(() => Source.ReadAllAsync<NoWayIn>(new MemoryStream("[]"u8.ToArray())));
    }

    public abstract class NoWayIn
    {
        public int Number { get; set; }
    }
}
