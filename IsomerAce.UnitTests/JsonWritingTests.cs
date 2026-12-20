using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>What the library's JSON target writes: each type, its options, and the sources it writes from.</summary>
public sealed class JsonWritingTests
{
    public enum Color
    {
        Red,
        Green = 5,
        Blue = 10,
    }

    [Flags]
    public enum Bits
    {
        None = 0,
        A = 1,
        B = 2,
        C = 4,
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public Address? Address { get; set; }

        public decimal? Total { get; set; }

        public DateTime? Placed { get; set; }

        public Color Color { get; set; }

        public Color? Maybe { get; set; }

        public List<string?> Notes { get; set; } = [];

        public List<Address?> Addresses { get; set; } = [];

        public Dictionary<string, string?> Tags { get; set; } = [];
    }

    public sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public sealed class Fields
    {
        public int Id = 3;

        public string? Name = "n";
    }

    public sealed class Money(decimal amount, string currency)
    {
        public decimal Amount { get; } = amount;

        public string Currency { get; } = currency;
    }

    public sealed class Price
    {
        public string? Name { get; set; }

        public Money? Cost { get; set; }

        public List<Money> Parts { get; set; } = [];
    }

    /// <summary>A target a user derives: money is text.</summary>
    private sealed class MoneyTarget : Writing
    {
        public MoneyTarget()
        {
            Put<Money>(static (writer, name, value) => writer.WriteString(name, value.Amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + value.Currency));
            PutElement<Money>(static (writer, value) => writer.WriteStringValue(value.Amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + value.Currency));
        }
    }

    private static void Element<T>(T value, string expected)
    {
        Assert.Equal(expected, Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(value), Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(Encoding.UTF8.GetBytes(expected), Mapper.Write(value, Json.ToUtf8(Writing.Default)));
    }

    private static void Named<T>(T value, string expected)
    {
        Assert.Equal("{\"V\":" + expected + "}", Mapper.Write(new Box<T> { V = value }, Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":" + expected + "}", JsonSerializer.Serialize(new Box<T> { V = value }));
    }

    public sealed class Box<T>
    {
        public T? V { get; set; }
    }

    [Fact]
    public void EveryTypeIsWrittenAsAnElement()
    {
        Element(true, "true");
        Element((byte)200, "200");
        Element((sbyte)-5, "-5");
        Element((short)-300, "-300");
        Element((ushort)60000, "60000");
        Element(-7, "-7");
        Element(4_000_000_000u, "4000000000");
        Element(-9_000_000_000L, "-9000000000");
        Element(ulong.MaxValue, "18446744073709551615");
        Element(1.5f, "1.5");
        Element(0.1 + 0.2, "0.30000000000000004");
        Element(12.50m, "12.50");
        Element(new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"), "\"0f8fad5b-d9cb-469f-a165-70867728950e\"");
        Element(new DateTime(2026, 12, 17, 10, 30, 5, DateTimeKind.Utc), "\"2026-12-17T10:30:05Z\"");
        Element(new DateTime(2026, 12, 17, 10, 30, 5, 120, DateTimeKind.Unspecified), "\"2026-12-17T10:30:05.12\"");
        Element(new DateTimeOffset(2026, 12, 17, 10, 30, 5, TimeSpan.FromHours(2)), "\"2026-12-17T10:30:05+02:00\"");
        Element(new TimeSpan(1, 2, 3, 4, 500), "\"1.02:03:04.5000000\"");
        Element(TimeSpan.FromMinutes(-90), "\"-01:30:00\"");
        Element(new byte[] { 1, 2, 3 }, "\"AQID\"");
        Element(Array.Empty<byte>(), "\"\"");
        Element('a', "\"a\"");
        Element('"', "\"\\u0022\"");
        Element('é', "\"\\u00E9\"");
        Element(new Uri("http://example.com/a?b=1"), "\"http://example.com/a?b=1\"");
        Element(new Uri("/relative", UriKind.Relative), "\"/relative\"");
        Element(new Version(1, 2, 3), "\"1.2.3\"");
        Element("text <&>", "\"text \\u003C\\u0026\\u003E\"");
        Element(Color.Green, "5");
        Element((Bits)5, "5");
#if NET
        Element(new DateOnly(2026, 12, 17), "\"2026-12-17\"");
        Element(new TimeOnly(10, 30, 5), "\"10:30:05\"");
        Element(new TimeOnly(10, 30, 5, 250), "\"10:30:05.2500000\"");
#endif
        using JsonDocument document = JsonDocument.Parse("{\"a\": [1, 2.50, \"x\"]}");
        Element(document.RootElement, "{\"a\":[1,2.50,\"x\"]}");
    }

    [Fact]
    public void EveryTypeIsWrittenNamed()
    {
        Named(true, "true");
        Named((byte)200, "200");
        Named((sbyte)-5, "-5");
        Named((short)-300, "-300");
        Named((ushort)60000, "60000");
        Named(-7, "-7");
        Named(4_000_000_000u, "4000000000");
        Named(-9_000_000_000L, "-9000000000");
        Named(ulong.MaxValue, "18446744073709551615");
        Named(1.5f, "1.5");
        Named(0.1 + 0.2, "0.30000000000000004");
        Named(12.50m, "12.50");
        Named(new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"), "\"0f8fad5b-d9cb-469f-a165-70867728950e\"");
        Named(new DateTime(2026, 12, 17, 10, 30, 5, DateTimeKind.Utc), "\"2026-12-17T10:30:05Z\"");
        Named(new DateTimeOffset(2026, 12, 17, 10, 30, 5, TimeSpan.FromHours(2)), "\"2026-12-17T10:30:05+02:00\"");
        Named(new TimeSpan(1, 2, 3, 4, 500), "\"1.02:03:04.5000000\"");
        Named(new byte[] { 1, 2, 3 }, "\"AQID\"");
        Named('a', "\"a\"");
        Named(new Uri("http://example.com/a?b=1"), "\"http://example.com/a?b=1\"");
        Named(new Version(1, 2, 3), "\"1.2.3\"");
        Named("text", "\"text\"");
        Named(Color.Green, "5");
#if NET
        Named(new DateOnly(2026, 12, 17), "\"2026-12-17\"");
        Named(new TimeOnly(10, 30, 5), "\"10:30:05\"");
#endif
        using JsonDocument document = JsonDocument.Parse("[true,null]");
        Assert.Equal("{\"V\":[true,null]}", Mapper.Write(new Box<JsonElement> { V = document.RootElement }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void ANullIsWrittenAsNullNamedAndAsAnElement()
    {
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<string>(), Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<int?>(), Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<byte[]>(), Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<Uri>(), Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<List<int>>(), Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<Address>(), Json.ToText(Writing.Default)));
        Assert.Equal("null", Mapper.Write((object?)null, Json.ToText(Writing.Default)));
        Assert.Equal("[1,null,3]", Mapper.Write(new int?[] { 1, null, 3 }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void AnEnumIsItsNumberUnlessTheTargetWritesNames()
    {
        Assert.Equal("{\"V\":5}", Mapper.Write(new Box<Color> { V = Color.Green }, Json.ToText(Writing.Default)));
        Assert.Equal("5", Mapper.Write(Color.Green, Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":99}", Mapper.Write(new Box<Color> { V = (Color)99 }, Json.ToText(Writing.Default)));

        Writing names = new(null, enumNames: true);

        Assert.Equal("{\"V\":\"Green\"}", Mapper.Write(new Box<Color> { V = Color.Green }, Json.ToText(names)));
        Assert.Equal("\"Green\"", Mapper.Write(Color.Green, Json.ToText(names)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<Color?>(), Json.ToText(names)));
        Assert.Equal("{\"V\":\"Blue\"}", Mapper.Write(new Box<Color?> { V = Color.Blue }, Json.ToText(names)));
        Assert.Equal("[\"Red\",\"Blue\"]", Mapper.Write(new[] { Color.Red, Color.Blue }, Json.ToText(names)));
        Assert.Equal("{\"V\":99}", Mapper.Write(new Box<Color> { V = (Color)99 }, Json.ToText(names)));
        Assert.Equal("{\"V\":\"A, C\"}", Mapper.Write(new Box<Bits> { V = Bits.A | Bits.C }, Json.ToText(names)));
        Assert.Equal("{\"V\":\"None\"}", Mapper.Write(new Box<Bits>(), Json.ToText(names)));
        Assert.Equal("{\"k\":\"Green\"}", Mapper.Write(new Dictionary<string, Color> { ["k"] = Color.Green }, Json.ToText(names)));
    }

    [Fact]
    public void ANameForAnEnumIsWhatTheSerializerWritesWithItsEnumConverter()
    {
        Writing names = new(null, enumNames: true);
        JsonSerializerOptions options = new() { Converters = { new JsonStringEnumConverter() } };

        Assert.Equal(JsonSerializer.Serialize(new Box<Color> { V = Color.Blue }, options), Mapper.Write(new Box<Color> { V = Color.Blue }, Json.ToText(names)));
        Assert.Equal(JsonSerializer.Serialize(new Box<Bits> { V = Bits.A | Bits.C }, options), Mapper.Write(new Box<Bits> { V = Bits.A | Bits.C }, Json.ToText(names)));
        Assert.Equal(JsonSerializer.Serialize(new[] { Color.Red, Color.Green }, options), Mapper.Write(new[] { Color.Red, Color.Green }, Json.ToText(names)));
        Assert.Equal(JsonSerializer.Serialize(new Order { Color = Color.Green, Maybe = Color.Blue }, options), Mapper.Write(new Order { Color = Color.Green, Maybe = Color.Blue }, Json.ToText(names)));
    }

    [Fact]
    public void EveryOtherTypeKeepsItsOwnFormWhenEnumsAreNames()
    {
        Writing names = new(null, enumNames: true);
        Order order = new() { Id = 5, Customer = "Ada", Total = 2.50m, Placed = new DateTime(2020, 1, 1), Notes = ["a", null] };

        Assert.Equal(Mapper.Write(order, Json.ToText(Writing.Default)).Replace("\"Color\":0", "\"Color\":\"Red\""), Mapper.Write(order, Json.ToText(names)));
        Assert.Equal("{\"V\":7}", Mapper.Write(new Box<int> { V = 7 }, Json.ToText(names)));
        Assert.Equal("{\"V\":\"AQID\"}", Mapper.Write(new Box<byte[]> { V = [1, 2, 3] }, Json.ToText(names)));
        Assert.Equal("{\"V\":\"a\"}", Mapper.Write(new Box<char> { V = 'a' }, Json.ToText(names)));
        Assert.Equal("{\"V\":\"1.2\"}", Mapper.Write(new Box<Version> { V = new Version(1, 2) }, Json.ToText(names)));
        Assert.Equal("{\"V\":12.50}", Mapper.Write(new Box<decimal> { V = 12.50m }, Json.ToText(names)));
    }

    [Fact]
    public void NullMembersAreLeftOutWhenTheTargetOmitsNulls()
    {
        Writing omit = new(null, omitNulls: true);
        JsonSerializerOptions options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        Order order = new() { Id = 5, Notes = ["a", null], Addresses = [null, new Address { City = "x" }] };

        Assert.Equal("{\"Id\":5,\"Color\":0,\"Notes\":[\"a\",null],\"Addresses\":[null,{\"City\":\"x\"}],\"Tags\":{}}", Mapper.Write(order, Json.ToText(omit)));
        Assert.Equal(JsonSerializer.Serialize(order, options), Mapper.Write(order, Json.ToText(omit)));
        Assert.Equal("{\"Id\":5,\"Color\":0,\"Notes\":[],\"Addresses\":[],\"Tags\":{}}", Mapper.Write(new Order { Id = 5 }, Json.ToText(omit)));
        Assert.Equal("{}", Mapper.Write(new Box<string>(), Json.ToText(omit)));
        Assert.Equal("{}", Mapper.Write(new Box<int?>(), Json.ToText(omit)));
        Assert.Equal("{}", Mapper.Write(new Box<byte[]>(), Json.ToText(omit)));
        Assert.Equal("null", Mapper.Write((object?)null, Json.ToText(omit)));
        Assert.Equal("[null,1]", Mapper.Write(new int?[] { null, 1 }, Json.ToText(omit)));
        Assert.Equal("[null,{\"V\":1}]", Mapper.Write(new Box<int?>?[] { null, new Box<int?> { V = 1 } }, Json.ToText(omit)));
    }

    [Fact]
    public void ANullInADictionaryIsWrittenWhateverTheTargetOmits()
    {
        Writing omit = new(null, omitNulls: true);
        JsonSerializerOptions whenWritingNull = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        Dictionary<string, string?> model = new() { ["a"] = "1", ["b"] = null };

        // The serializer keeps the null entries of a dictionary, and so does the target: a key is data, not a member.
        Assert.Equal("{\"a\":\"1\",\"b\":null}", Mapper.Write(model, Json.ToText(omit)));
        Assert.Equal(JsonSerializer.Serialize(model, whenWritingNull), Mapper.Write(model, Json.ToText(omit)));
        Assert.Equal("{\"D\":{\"b\":null}}", Mapper.Write(new { D = new Dictionary<string, string?> { ["b"] = null }, N = (string?)null }, Json.ToText(omit)));
        Assert.Equal("{\"a\":null,\"b\":\"x\"}", Mapper.Write(new Dictionary<string, string?> { ["a"] = null, ["b"] = "x" }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void AnEncoderEscapesNamesAndValues()
    {
        Writing relaxed = new(null, encoder: JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
        JsonSerializerOptions options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        Dictionary<string, string> model = new() { ["<k>&é+"] = "<v>&é+'\"" };

        Assert.Equal("{\"<k>&é+\":\"<v>&é+'\\\"\"}", Mapper.Write(model, Json.ToText(relaxed)));
        Assert.Equal(JsonSerializer.Serialize(model, options), Mapper.Write(model, Json.ToText(relaxed)));
        Assert.Equal("{\"\\u003Ck\\u003E\\u0026\\u00E9\\u002B\":\"\\u003Cv\\u003E\\u0026\\u00E9\\u002B\\u0027\\u0022\"}", Mapper.Write(model, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(model), Mapper.Write(model, Json.ToText(Writing.Default)));
        Assert.Equal("\"<&é日\"", Mapper.Write("<&é日", Json.ToText(relaxed)));
        Assert.Equal(Encoding.UTF8.GetBytes("{\"<k>&é+\":\"<v>&é+'\\\"\"}"), Mapper.Write(model, Json.ToUtf8(relaxed)));
    }

    [Fact]
    public void AWriterOfTheCallersHasItsOwnEncoderForValuesAndTheTargetsForNames()
    {
        Writing relaxed = new(null, encoder: JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
        Dictionary<string, string> model = new() { ["<k>"] = "<v>" };

        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            Mapper.Write(model, relaxed.To(writer));
        }

        Assert.Equal("{\"<k>\":\"\\u003Cv\\u003E\"}", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void ANamingPolicyChangesEveryName()
    {
        Writing camel = new(JsonNamingPolicy.CamelCase);

        Assert.Equal("{\"id\":1,\"customer\":null,\"address\":{\"city\":\"x\",\"street\":null},\"total\":null,\"placed\":null,\"color\":0,\"maybe\":null,\"notes\":[],\"addresses\":[],\"tags\":{}}",
            Mapper.Write(new Order { Id = 1, Address = new Address { City = "x" } }, Json.ToText(camel)));
        Assert.Equal(Mapper.Write(new Order(), Json.ToText(camel)), Mapper.Write(new Order(), Json.ToText(Writing.Web)));
    }

    [Fact]
    public void ANamingPolicyLeavesTheKeysOfADictionaryAlone()
    {
        Dictionary<string, int> model = new() { ["FirstKey"] = 1, ["Second"] = 2 };

        Assert.Equal("{\"FirstKey\":1,\"Second\":2}", Mapper.Write(model, Json.ToText(Writing.Default)));
        Assert.Equal("{\"FirstKey\":1,\"Second\":2}", Mapper.Write(model, Json.ToText(Writing.Web)));
        Assert.Equal(JsonSerializer.Serialize(model, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Mapper.Write(model, Json.ToText(Writing.Web)));
        Assert.Equal("{\"FirstKey\":1,\"Second\":2}", JsonSerializer.Serialize(model, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal("{\"tags\":{\"Big\":\"x\"}}", Mapper.Write(new { Tags = new Dictionary<string, string> { ["Big"] = "x" } }, Json.ToText(Writing.Web)));
    }

    [Fact]
    public void ADictionaryWithMoreDistinctKeysThanTheTargetKeepsIsWrittenRight()
    {
        Dictionary<string, int> model = [];

        for (int index = 0; index < 5_000; index++)
        {
            model["Key" + index] = index;
        }

        string expected = JsonSerializer.Serialize(model);

        Assert.Equal(expected, Mapper.Write(model, Json.ToText(Writing.Default)));
        Assert.Equal(expected, Mapper.Write(model, Json.ToText(Writing.Default)));
        Assert.Equal(expected, Mapper.Write(model, Json.ToText(Writing.Web)));
    }

    [Fact]
    public void ANamingPolicyOfOnesOwnIsUsed()
    {
        Writing upper = new(new UpperPolicy());

        Assert.Equal("{\"ID\":3,\"NAME\":\"n\"}", Mapper.Write(new Fields(), Json.ToText(upper)));
        Assert.Equal("{\"a\":1}", Mapper.Write(new Dictionary<string, int> { ["a"] = 1 }, Json.ToText(upper)));
    }

    private sealed class UpperPolicy : JsonNamingPolicy
    {
        public override string ConvertName(string name) => name.ToUpperInvariant();
    }

    [Fact]
    public void PublicFieldsAreWrittenWhichTheSerializerDoesNotDoByDefault()
    {
        Assert.Equal("{\"Id\":3,\"Name\":\"n\"}", Mapper.Write(new Fields(), Json.ToText(Writing.Default)));
        Assert.Equal("{}", JsonSerializer.Serialize(new Fields()));
        Assert.Equal(JsonSerializer.Serialize(new Fields(), new JsonSerializerOptions { IncludeFields = true }), Mapper.Write(new Fields(), Json.ToText(Writing.Default)));
    }

    [Fact]
    public void ATargetDerivedFromItRegistersPutsOfItsOwn()
    {
        MoneyTarget target = new();
        Price price = new() { Name = "Anvil", Cost = new Money(12.5m, "NOK"), Parts = [new Money(1m, "EUR"), new Money(2.255m, "EUR")] };

        Assert.Equal("{\"Name\":\"Anvil\",\"Cost\":\"12.50 NOK\",\"Parts\":[\"1.00 EUR\",\"2.26 EUR\"]}", Mapper.Write(price, Json.ToText(target)));
        Assert.Equal("\"3.00 USD\"", Mapper.Write(new Money(3m, "USD"), Json.ToText(target)));
        Assert.Equal("{\"Name\":null,\"Cost\":null,\"Parts\":[]}", Mapper.Write(new Price(), Json.ToText(target)));
        Assert.Equal("[{\"Name\":\"a\",\"Cost\":\"1.00 X\",\"Parts\":[]}]", Mapper.WriteAll(new[] { new Price { Name = "a", Cost = new Money(1m, "X") } }, Json.ToText(target)));
        Assert.Equal("{\"Name\":\"Anvil\",\"Cost\":{\"Amount\":12.5,\"Currency\":\"NOK\"},\"Parts\":[{\"Amount\":1,\"Currency\":\"EUR\"},{\"Amount\":2.255,\"Currency\":\"EUR\"}]}",
            Mapper.Write(price, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void ADerivedTargetKeepsTheOptionsItPassesOn()
    {
        OptionTarget target = new();

        Assert.Equal("{\"name\":\"Anvil\",\"cost\":\"7.00 NOK\",\"parts\":[]}", Mapper.Write(new Price { Name = "Anvil", Cost = new Money(7m, "NOK") }, Json.ToText(target)));
        Assert.Equal("{\"parts\":[]}", Mapper.Write(new Price(), Json.ToText(target)));
        Assert.Equal("{\"color\":\"Green\"}", Mapper.Write(new { Color = Color.Green }, Json.ToText(target)));
    }

    private sealed class OptionTarget : Writing
    {
        public OptionTarget()
            : base(JsonNamingPolicy.CamelCase, enumNames: true, omitNulls: true)
        {
            Put<Money>(static (writer, name, value) => writer.WriteString(name, value.Amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + value.Currency));
        }
    }

    [Fact]
    public void AJsonElementIsWrittenAsItIsInAnObjectAndAsAnItem()
    {
        using JsonDocument document = JsonDocument.Parse(" { \"a\" : [ 1 , 2 ] , \"b\" : \"é\" } ");

        Assert.Equal("{\"Item\":{\"a\":[1,2],\"b\":\"\\u00E9\"}}", Mapper.Write(new { Item = document.RootElement }, Json.ToText(Writing.Default)));
        Assert.Equal("{\"a\":[1,2],\"b\":\"\\u00E9\"}", Mapper.Write(document.RootElement, Json.ToText(Writing.Default)));
        Assert.Equal("[{\"a\":[1,2],\"b\":\"\\u00E9\"}]", Mapper.WriteAll(new[] { document.RootElement }, Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":null}", Mapper.Write(new Box<JsonElement?>(), Json.ToText(Writing.Default)));
        Assert.Equal("{\"x\":{\"a\":[1,2],\"b\":\"\\u00E9\"}}", Mapper.Write(new Dictionary<string, JsonElement> { ["x"] = document.RootElement }, Json.ToText(Writing.Default)));
        Assert.Equal("{\"x\":{\"a\":[1,2],\"b\":\"\\u00E9\"}}", Mapper.Write(new Dictionary<string, object> { ["x"] = document.RootElement }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void ANumberThatIsNotFiniteThrows()
    {
        Assert.Throws<ArgumentException>(() => Mapper.Write(double.NaN, Json.ToText(Writing.Default)));
        Assert.Throws<ArgumentException>(() => Mapper.Write(new Box<double> { V = double.PositiveInfinity }, Json.ToText(Writing.Default)));
        Assert.Throws<ArgumentException>(() => Mapper.Write(new[] { 1f, float.NaN }, Json.ToText(Writing.Default)));
        Assert.Throws<ArgumentException>(() => Mapper.Write(new Box<float> { V = float.NegativeInfinity }, Json.ToUtf8(Writing.Default)));
        Assert.Equal("{\"V\":1}", Mapper.Write(new Box<double> { V = 1 }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void AFailedWriteLeavesTheTargetUsable()
    {
        Assert.Throws<ArgumentException>(() => Mapper.Write(new Box<double> { V = double.NaN }, Json.ToText(Writing.Default)));
        Assert.Equal("{\"V\":2}", Mapper.Write(new Box<double> { V = 2 }, Json.ToText(Writing.Default)));
        Assert.Equal("[1]", Mapper.Write(new[] { 1 }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void NamesAndUnwrittenSayWhatAModelHolds()
    {
        Assert.Equal(["Id", "Customer", "Address", "Total", "Placed", "Color", "Maybe", "Notes", "Addresses", "Tags"], Writing.Default.Names<Order>());
        Assert.Empty(Writing.Default.Unwritten<Order>());
        Assert.Equal(["City", "Street"], Writing.Default.Names<Address>());
        Assert.Equal(["Id", "Name"], Writing.Default.Names<Fields>());

        // The names are the source's, before the naming policy.
        Assert.Equal(["Id", "Name"], Writing.Web.Names<Fields>());
        Assert.Empty(Writing.Default.Names<List<int>>());
        Assert.Throws<InvalidOperationException>(() => Writing.Default.Names<DataRow>());
    }

    [Fact]
    public void AMethodForOnesOwnLoopWritesLikeWrite()
    {
        Action<Order, Utf8JsonWriter> write = Writing.Default.For<Order>();

        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartArray();
            write(new Order { Id = 1 }, writer);
            write(new Order { Id = 2 }, writer);
            writer.WriteEndArray();
        }

        Assert.Equal(Mapper.WriteAll(new[] { new Order { Id = 1 }, new Order { Id = 2 } }, Json.ToText(Writing.Default)), Encoding.UTF8.GetString(stream.ToArray()));
    }

    // ---- tables, readers, rows, files and sources of one's own ----

    private static DataTable Table()
    {
        DataTable table = new("Items");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Columns.Add("Born", typeof(DateTime));
        table.Columns.Add("Code", typeof(Guid));
        table.Columns.Add("Raw", typeof(byte[]));
        table.Rows.Add(1, "Anvil", 2.50m, new DateTime(2020, 1, 2, 3, 4, 5), new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"), new byte[] { 1, 2 });
        table.Rows.Add(2, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value);
        return table;
    }

    private const string Rows =
        "[{\"Id\":1,\"Name\":\"Anvil\",\"Price\":2.50,\"Born\":\"2020-01-02T03:04:05\",\"Code\":\"0f8fad5b-d9cb-469f-a165-70867728950e\",\"Raw\":\"AQI=\"},"
        + "{\"Id\":2,\"Name\":null,\"Price\":null,\"Born\":null,\"Code\":null,\"Raw\":null}]";

    [Fact]
    public void ATableItsReaderAndItsRowsAreWritten()
    {
        DataTable table = Table();

        Assert.Equal(Rows, Mapper.WriteAll(table, Json.ToText(Writing.Default)));
        Assert.Equal(Rows, Mapper.WriteAll(table.Rows, Json.ToText(Writing.Default)));

        using (DbDataReader reader = table.CreateDataReader())
        {
            Assert.Equal(Rows, Mapper.WriteAll(reader, Json.ToText(Writing.Default)));
        }

        Assert.Equal(Rows.Substring(1, Rows.IndexOf("},{", StringComparison.Ordinal)), Mapper.Write(table.Rows[0], Json.ToText(Writing.Default)));
        Assert.Equal(Rows, Mapper.WriteAll(table.Rows.Cast<DataRow>().ToList(), Json.ToText(Writing.Default)));
        Assert.Equal("[]", Mapper.WriteAll(new DataTable(), Json.ToText(Writing.Default)));
        Assert.Equal(["Id", "Name", "Price", "Born", "Code", "Raw"], Writing.Default.Names(table.Rows[0]));
    }

    [Fact]
    public void ColumnNamesAreNamedByThePolicyAndNullsCanBeLeftOut()
    {
        DataTable table = Table();

        Assert.StartsWith("[{\"id\":1,\"name\":\"Anvil\",\"price\":2.50,", Mapper.WriteAll(table, Json.ToText(Writing.Web)));
        Assert.EndsWith("{\"id\":2}]", Mapper.WriteAll(table, Json.ToText(new Writing(JsonNamingPolicy.CamelCase, omitNulls: true))));
    }

    [Fact]
    public void TheRowAReaderIsOnIsOneItem()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();

        using (SqliteCommand create = connection.CreateCommand())
        {
            create.CommandText = "create table Item (Id integer, Name text, Price real, Note text); insert into Item values (1, 'Anvil', 2.5, null), (2, null, 4, 'x')";
            create.ExecuteNonQuery();
        }

        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select * from Item order by Id";

        using SqliteDataReader reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal("{\"Id\":1,\"Name\":\"Anvil\",\"Price\":2.5,\"Note\":null}", Mapper.Write(reader, Json.ToText(Writing.Default)));

        // Writing the row does not move the reader.
        Assert.Equal("{\"Id\":1,\"Name\":\"Anvil\",\"Price\":2.5,\"Note\":null}", Mapper.Write(reader, Json.ToText(Writing.Default)));
        Assert.True(reader.Read());
        Assert.Equal("{\"Id\":2,\"Name\":null,\"Price\":4,\"Note\":\"x\"}", Mapper.Write(reader, Json.ToText(Writing.Default)));
        Assert.False(reader.Read());
    }

    [Fact]
    public void ACsvFileIsWrittenAsTextFieldsWithEmptyOnesNull()
    {
        using MemoryStream file = new(Encoding.UTF8.GetBytes("Id,Name\n1,Anvil\n2,\n"));
        using CsvReader csv = Csv.From(file).Open();

        Assert.Equal("[{\"Id\":\"1\",\"Name\":\"Anvil\"},{\"Id\":\"2\",\"Name\":null}]", Mapper.WriteAll(csv, Json.ToText(Writing.Default)));
    }

    /// <summary>A source of one's own: a text is a list of values, found by position, and it lists its names.</summary>
    private sealed class PairSource : Source<string>
    {
        public override string Description => "the parts of the line";

        private static readonly string[] Keys = ["Key", "Value", "Size"];

        protected override IReadOnlyList<string>? Names => Keys;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            int index = Array.IndexOf(Keys, names[0]);

            return index < 0 ? null : Of<int, string>(Part, index, $"Part {index}");
        }

        private static string Part(string line, int index) => line.Split(';')[index];
    }

    [Fact]
    public void ASourceOfOnesOwnWritesWhatItNames()
    {
        PairSource source = new();

        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            Mapper.Write(source.Item("a;b;3"), Writing.Default.To(writer));
        }

        Assert.Equal("{\"Key\":\"a\",\"Value\":\"b\",\"Size\":\"3\"}", Encoding.UTF8.GetString(stream.ToArray()));
    }
}
