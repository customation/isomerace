using System.Buffers;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using IsomerAce;
using IsomerAce.Data;
using IsomerAce.Json;
using Microsoft.Data.Sqlite;

// Not in IsomerAce.UnitTests: inside a namespace under IsomerAce the name Json means the
// namespace IsomerAce.Json, and the tests there have a JsonTarget of their own. The examples of the
// document are written as a caller outside the library writes them.
namespace JsonDocumentation;

/// <summary>The examples of docs/json.md, as they are written there.</summary>
[Collection("JsonElementRegistration")]
public sealed class JsonDocumentationTests : IDisposable
{
    public sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public sealed class Line
    {
        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public Address? Address { get; set; }

        public decimal Total { get; set; }

        public DateTime? Placed { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    public enum Status
    {
        New = 1,
        Paid = 2,
        Shipped = 3,
    }

    [Flags]
    public enum Rights
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    public sealed class Ticket
    {
        public int Id { get; set; }

        public Status Status { get; set; }

        public Rights Rights { get; set; }
    }

    public sealed class Customer
    {
        public string? FirstName { get; set; }

        [SourceName("nick")]
        public string? Alias { get; set; }
    }

    public sealed class Basket
    {
        public Dictionary<string, int> Counts { get; set; } = [];

        public Dictionary<string, Line> Lines { get; set; } = [];
    }

    public sealed class Envelope
    {
        public int Number { get; set; }

        public JsonElement Payload { get; set; }

        public object? Extra { get; set; }
    }

    public sealed class Letter
    {
        public int Number { get; set; }

        public Address? Payload { get; set; }
    }

    public sealed class Product
    {
        public int Id { get; set; }

        public string? Name { get; set; }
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
    }

    public sealed class MoneyTarget : JsonTarget
    {
        public MoneyTarget()
        {
            Put<Money>(static (writer, name, value) => writer.WriteString(name, Text(value)));
            PutElement<Money>(static (writer, value) => writer.WriteStringValue(Text(value)));
        }

        private static string Text(Money money) => money.Amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + money.Currency;
    }

    public sealed class Settings
    {
        public Status Status { get; set; }

        public Rights? Rights { get; set; }

        public int Retries { get; set; }
    }

    public sealed class SettingsSource : Source<string>
    {
        private static readonly MethodInfo EnumerationMethod = typeof(SettingsSource).GetMethod(nameof(Enumeration), BindingFlags.NonPublic | BindingFlags.Static)!;

        public SettingsSource()
        {
            Convert<string, int>(static text => int.Parse(text, CultureInfo.InvariantCulture));
            Convert<string>(ToEnum);
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => Try<string, string>(Setting, names[0].ToLowerInvariant(), $"Setting '{names[0]}'");

        private static bool Setting(string line, string key, out string value)
        {
            foreach (string part in line.Split(';'))
            {
                string[] pair = part.Split('=');

                if (pair.Length == 2 && pair[0] == key)
                {
                    value = pair[1];
                    return true;
                }
            }

            value = null!;
            return false;
        }

        private static Delegate? ToEnum(Type wanted)
            => wanted.IsEnum
                ? EnumerationMethod.MakeGenericMethod(wanted).CreateDelegate(typeof(Func<,>).MakeGenericType(typeof(string), wanted))
                : null;

        private static T Enumeration<T>(string text)
            where T : struct, Enum
            => (T)Enum.Parse(typeof(T), text, ignoreCase: true);
    }

    public sealed class Renamed
    {
        [System.Text.Json.Serialization.JsonPropertyName("full_name")]
        public string? Name { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public int Hidden { get; set; }
    }

    public readonly record struct Opaque;

    public sealed class Holder
    {
        public Opaque Opaque { get; set; }
    }

    public sealed record Shape(string Name, int Sides = 3);

    private const string OrderText = """{"id":7,"customer":"Ada","address":{"city":"London","street":"Main St"},"total":25.5,"placed":"2026-03-01T10:00:00Z","lines":[{"product":"Anvil","quantity":2},{"product":"Rope","quantity":1}]}""";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public JsonDocumentationTests()
    {
        _connection.Open();

        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            create table Product (Id integer primary key, Name text);
            create table Item (Id integer primary key, Name text, Price real);
            insert into Item values (1, 'Anvil', 2.5), (2, null, 4), (3, 'Rope', 0.5);
            """;
        command.ExecuteNonQuery();
    }

    public void Dispose() => _connection.Dispose();

    private static Order SampleOrder() => new()
    {
        Id = 7,
        Customer = "Ada",
        Address = new Address { City = "London", Street = "Main St" },
        Total = 25.5m,
        Lines = [new Line { Product = "Anvil", Quantity = 2 }, new Line { Product = "Rope", Quantity = 1 }],
    };

    [Fact]
    public void AnOpenConversionReadsAnEnumByName()
    {
        Settings settings = Mapper<Settings>.Map(new SettingsSource().Item("status=paid;rights=read, write;retries=3"))!;
        Settings partial = Mapper<Settings>.Map(new SettingsSource().Item("retries=1"))!;

        Assert.Equal(Status.Paid, settings.Status);
        Assert.Equal(Rights.Read | Rights.Write, settings.Rights);
        Assert.Equal(3, settings.Retries);
        Assert.Equal((Status)0, partial.Status);
        Assert.Null(partial.Rights);
    }

    [Fact]
    public void ReadingAnObjectFromText()
    {
        Order? order = Mapper<Order>.Map(Json.From(OrderText));

        Assert.Equal(7, order!.Id);
        Assert.Equal("Ada", order.Customer);
        Assert.Equal("London", order.Address!.City);
        Assert.Equal(25.5m, order.Total);
        Assert.Equal(new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc), order.Placed);
        Assert.Equal(["Anvil", "Rope"], order.Lines.Select(line => line.Product));
    }

    [Fact]
    public void ReadingFromBytesAndAStream()
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(OrderText);
        using MemoryStream stream = new(utf8);

        Order? fromBytes = Mapper<Order>.Map(Json.From(utf8));
        Order? fromStream = Mapper<Order>.Map(Json.From(stream));

        Assert.Equal(7, fromBytes!.Id);
        Assert.Equal(7, fromStream!.Id);
    }

    [Fact]
    public void ReadingFromAFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "isomerace-json-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, OrderText);

        try
        {
            Order? fromFile = Mapper<Order>.Map(Json.File(path));

            Assert.Equal(7, fromFile!.Id);
            Assert.Equal(["Anvil", "Rope"], fromFile.Lines.Select(line => line.Product));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadingSingleValuesAndLists()
    {
        int five = Mapper<int>.Map(Json.From("5"));
        List<Order>? orders = Mapper<List<Order>>.Map(Json.From($"[{OrderText},{OrderText}]"));
        List<Order> same = Mapper<Order>.MapAll(Json.From($"[{OrderText},{OrderText}]"));
        List<int> numbers = JsonSource.Default.ReadAll<int>("[1,2,3]"u8);
        Order? nothing = Mapper<Order>.Map(Json.From("null"));

        Assert.Equal(5, five);
        Assert.Equal(2, orders!.Count);
        Assert.Equal(2, same.Count);
        Assert.Equal([1, 2, 3], numbers);
        Assert.Null(nothing);
    }

    [Fact]
    public void ANameIsMatchedExactlyThenAsThePolicyGivesIt()
    {
        Customer exactWins = Mapper<Customer>.Map(Json.From("""{"FirstName":"Exact","firstName":"Camel"}"""))!;
        Customer camel = Mapper<Customer>.Map(Json.From("""{"firstName":"Camel"}"""))!;
        Customer alias = Mapper<Customer>.Map(Json.From("""{"nick":"Countess"}"""))!;
        Customer snake = Mapper<Customer>.Map(Json.From("""{"first_name":"Snake"}""", new JsonSource(JsonNamingPolicy.SnakeCaseLower)))!;
        Customer ownNameOnly = Mapper<Customer>.Map(Json.From("""{"firstName":"Camel","FirstName":"Own"}""", new JsonSource(null)))!;
        Customer missing = Mapper<Customer>.Map(Json.From("""{"firstName":null}"""))!;

        Assert.Equal("Exact", exactWins.FirstName);
        Assert.Equal("Camel", camel.FirstName);
        Assert.Equal("Countess", alias.Alias);
        Assert.Equal("Snake", snake.FirstName);
        Assert.Equal("Own", ownNameOnly.FirstName);
        Assert.Null(missing.FirstName);
    }

    [Fact]
    public void AnEnumIsANumberOrAName()
    {
        Ticket byName = Mapper<Ticket>.Map(Json.From("""{"id":1,"status":"paid","rights":"read, WRITE"}"""))!;
        Ticket byNumber = Mapper<Ticket>.Map(Json.From("""{"id":2,"status":3,"rights":3}"""))!;
        DataException refused = Assert.Throws<DataException>(() => Mapper<Ticket>.Map(Json.From("""{"status":"3"}""")));
        DataException unknown = Assert.Throws<DataException>(() => Mapper<Ticket>.Map(Json.From("""{"status":"Lost"}""")));

        Assert.Equal(Status.Paid, byName.Status);
        Assert.Equal(Rights.Read | Rights.Write, byName.Rights);
        Assert.Equal(Status.Shipped, byNumber.Status);
        Assert.Equal(Rights.Read | Rights.Write, byNumber.Rights);
        Assert.StartsWith("Property 'status' could not be read into Ticket.Status (Status): ", refused.Message, StringComparison.Ordinal);
        Assert.StartsWith("Property 'status' could not be read into Ticket.Status (Status): ", unknown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnObjectIsADictionary()
    {
        Basket basket = Mapper<Basket>.Map(Json.From("""{"counts":{"Apples":3,"Pears":4},"lines":{"a":{"product":"Anvil","quantity":2}}}"""))!;

        Assert.Equal(3, basket.Counts["Apples"]);
        Assert.Equal(4, basket.Counts["Pears"]);
        Assert.Equal("Anvil", basket.Lines["a"].Product);
        Assert.Equal(2, basket.Lines["a"].Quantity);
    }

    [Fact]
    public void AnElementMemberOutlivesTheDocument()
    {
        Envelope envelope = Mapper<Envelope>.Map(Json.From("""{"number":1,"payload":{"city":"Rome","tags":["a","b"]},"extra":[1,2]}"""))!;

        Assert.Equal("Rome", envelope.Payload.GetProperty("city").GetString());
        Assert.Equal(2, envelope.Payload.GetProperty("tags").GetArrayLength());
        Assert.Equal(2, ((JsonElement)envelope.Extra!).GetArrayLength());
    }

    [Fact]
    public void AWrongKindNamesThePropertyAndTheMember()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"id":"seven"}""")));

        Assert.StartsWith("Property 'id' could not be read into Order.Id (Int32): ", error.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<InvalidOperationException>(error.InnerException);
        Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"id":3000000000}""")));
        Assert.ThrowsAny<JsonException>(() => Mapper<Order>.Map(Json.From("""{"id":""")));
        Assert.Throws<ArgumentNullException>(() => Mapper<Order>.Map(Json.From((string)null!)));
    }

    [Fact]
    public void ARootCanBeADictionaryAnElementOrAnEnumNumberThatIsNoMember()
    {
        Dictionary<string, int>? counts = Mapper<Dictionary<string, int>>.Map(Json.From("""{"Apples":3,"Pears":4}"""));
        JsonElement element = Mapper<JsonElement>.Map(Json.From("""{"a":[1,2]}"""));
        List<JsonElement> elements = Mapper<JsonElement>.MapAll(Json.From("""[{"a":1},{"a":2}]"""));
        Ticket unnamed = Mapper<Ticket>.Map(Json.From("""{"status":9}"""))!;
        Order wrongCase = Mapper<Order>.Map(Json.From("""{"ID":9}"""))!;

        Assert.Equal(4, counts!["Pears"]);
        Assert.Equal(2, element.GetProperty("a").GetArrayLength());
        Assert.Equal([1, 2], elements.Select(item => item.GetProperty("a").GetInt32()));
        Assert.Equal((Status)9, unnamed.Status);
        Assert.Equal(0, wrongCase.Id);
    }

    [Fact]
    public void AFailingEntryOfADictionaryIsNamed()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Basket>.Map(Json.From("""{"counts":{"a":"x"}}""")));

        Assert.StartsWith("Property 'counts' could not be read into Basket.Counts (Dictionary`2): The entry 'a' could not be read as Int32: ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFailingElementOfAListIsNamed()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"lines":[{"product":"a"},5]}""")));

        Assert.Contains("A JSON object is wanted, and this is a JSON number.", error.Message, StringComparison.Ordinal);

        error = Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"id":"x"}""")));
        Assert.StartsWith("Property 'id' could not be read into Order.Id (Int32): ", error.Message, StringComparison.Ordinal);

        error = Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"Id":"x"}""")));
        Assert.StartsWith("Property 'id' could not be read into Order.Id (Int32): ", error.Message, StringComparison.Ordinal);

        error = Assert.Throws<DataException>(() => Mapper<Order>.MapAll(Json.From("""[{"id":1},5]""")));
        Assert.Equal("Order could not be read: A JSON object is wanted, and this is a JSON number.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("5")));
        Assert.Equal("Order could not be read: A JSON object is wanted, and this is a JSON number.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<int>.MapAll(Json.From("""[1,"x"]""")));
        Assert.StartsWith("Element 1 of the JSON array could not be read into Int32: ", error.Message, StringComparison.Ordinal);

        error = Assert.Throws<DataException>(() => Mapper<int>.Map(Json.From("\"x\"")));
        Assert.StartsWith("The JSON could not be read into Int32: ", error.Message, StringComparison.Ordinal);

        error = Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"lines":[{"product":"a"},{"quantity":1},3]}""")));
        Assert.Equal("Property 'lines' could not be read into Order.Lines (List`1): The element at index 2 could not be read as Line: A JSON object is wanted, and this is a JSON number.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Basket>.Map(Json.From("""{"lines":{"a":5}}""")));
        Assert.Equal(
            "Property 'lines' could not be read into Basket.Lines (Dictionary`2): The entry 'a' could not be read as Line: A JSON object is wanted, and this is a JSON number.",
            error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Basket>.Map(Json.From("""{"counts":{"a":1,"b":[]}}""", new JsonSource())));
        Assert.StartsWith("Property 'counts' could not be read into Basket.Counts (Dictionary`2): The entry 'b' could not be read as Int32: ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLimitsOfReading()
    {
        List<Line?> nullElement = Mapper<List<Line?>>.Map(Json.From("[null]"))!;
        Renamed renamed = Mapper<Renamed>.Map(Json.From("""{"full_name":"A","name":"B","hidden":4}"""))!;
        Shape shape = Mapper<Shape>.Map(Json.From("""{"name":"Square"}"""))!;

        Assert.Single(nullElement);
        Assert.Null(nullElement[0]);
        Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"address":5}""")));
        Assert.Equal("A", renamed.Name);
        Assert.Equal(0, renamed.Hidden);
        Assert.Equal(3, shape.Sides);
        Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"total":"25.5"}""")));
        Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"customer":5}""")));
        Assert.Throws<DataException>(() => Mapper<Order>.Map(Json.From("""{"id":1.5}""")));
        Assert.ThrowsAny<Exception>(() => Mapper<List<int>>.Map(Json.From("[1,null]")));
        Assert.Equal("Property 'opaque' could not be read into Holder.Opaque (Opaque): A JSON object is wanted, and this is a JSON number.", Assert.Throws<DataException>(() => Mapper<Holder>.Map(Json.From("""{"opaque":5}"""))).Message);
    }

    /// <summary>A number of many digits, and one out of range, under "Types".</summary>
    [Fact]
    public void AFloatingPointNumberOfManyDigitsOrOutOfRange()
    {
        // The middle between 2 to the power of 65, which is the nearest as its last bit is zero, and the number after it.
        const string middle = "36893488147419107328.0";
        const string large = "1e999";
        // Just beyond the largest: the middle between it and the number that would follow.
        const string beyond = "1.797693134862315808e308";
        Assert.Equal(Math.Pow(2, 65), Mapper<double>.Map(Json.From(middle)));
        Assert.Equal(Math.Pow(2, 65), Mapper<double>.Map(JsonDocument.Parse(middle).RootElement));
        Assert.Equal(1.00000012f, Mapper<float>.Map(Json.From("1.00000017881393432617187499")));
#if NET
        Assert.Equal(double.PositiveInfinity, Mapper<double>.Map(Json.From(beyond)));
        Assert.Equal(double.PositiveInfinity, Mapper<double>.Map(Json.From(large)));
        Assert.Equal(float.NegativeInfinity, Mapper<float>.Map(Json.From("-" + large)));
#else
        Assert.Throws<DataException>(() => Mapper<double>.Map(Json.From(beyond)));
        Assert.Throws<DataException>(() => Mapper<double>.Map(JsonDocument.Parse(beyond).RootElement));
        Assert.Throws<DataException>(() => Mapper<double>.Map(Json.From(large)));
        Assert.Throws<DataException>(() => Mapper<float>.Map(Json.From("-" + large)));
#endif
    }

    [Fact]
    public void TheLimitsOfWriting()
    {
        Renamed renamed = new() { Name = "A", Hidden = 4 };

        Assert.Equal("""{"full_name":"A"}""", Mapper.Write(renamed, Json.ToText()));
        Assert.Equal("""{"full_name":"A"}""", JsonSerializer.Serialize(renamed));
        Assert.Throws<ArgumentException>(() => Mapper.Write(double.NaN, Json.ToText()));
        Assert.Equal("""{"A":1}""", Mapper.Write(new Dictionary<string, int> { ["A"] = 1 }, Json.ToText()));
        Assert.Equal("""{"FirstKey":1,"firstKey":2}""", Mapper.Write(new Dictionary<string, int> { ["FirstKey"] = 1, ["firstKey"] = 2 }, Json.ToText(JsonTarget.Web)));
        Assert.Equal("""{"a\uFFFDb":1}""", Mapper.Write(new Dictionary<string, int> { ["a\ud800b"] = 1 }, Json.ToText()));
        Assert.Equal("123456789012345678901234567890", Mapper.Write(System.Numerics.BigInteger.Parse("123456789012345678901234567890"), Json.ToText()));
        Assert.Equal("5", Mapper.Write((nint)5, Json.ToText()));
        Assert.Equal("5", Mapper.Write((nuint)5, Json.ToText()));
        Assert.Equal("""{"1":"a"}""", Mapper.Write(new Dictionary<int, string> { [1] = "a" }, Json.ToText()));
        Assert.Equal("""[{"Key":{"Item1":1,"Item2":2},"Value":"a"}]""", Mapper.Write(new Dictionary<(int, int), string> { [(1, 2)] = "a" }, Json.ToText()));
#if NET
        Assert.Equal(JsonSerializer.Serialize((Half)1.5), Mapper.Write((Half)1.5, Json.ToText()));
        Assert.Equal(JsonSerializer.Serialize((Int128)5), Mapper.Write((Int128)5, Json.ToText()));
        Assert.Equal(JsonSerializer.Serialize((UInt128)5), Mapper.Write((UInt128)5, Json.ToText()));
#endif
    }

    [Fact]
    public void AStreamIsReadOneElementAtATime()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes($"[{OrderText},{OrderText},{OrderText}]"));
        int count = 0;

        foreach (Order order in Mapper<Order>.Stream(Json.From(stream)))
        {
            count += order.Lines.Count;
        }

        Assert.Equal(6, count);
        Assert.True(stream.CanRead);
    }

    [Fact]
    public async Task AStreamIsReadWithoutBlocking()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes($"[{OrderText},{OrderText}]"));
        List<int> ids = [];

        await foreach (Order order in Mapper<Order>.StreamAsync(Json.From(stream)))
        {
            ids.Add(order.Id);
        }

        Assert.Equal([7, 7], ids);
    }

    [Fact]
    public void ReadingAStreamThatIsNotAnArrayOrHasMoreAfterIt()
    {
        using MemoryStream notArray = new("""{"id":1}"""u8.ToArray());
        using MemoryStream trailing = new("[1,2] 3"u8.ToArray());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Order>.Stream(Json.From(notArray)).ToList());

        Assert.Equal("MapAll and Stream read the elements of a JSON array, and the document starts with a JSON object. Use Map for a single value.", error.Message);
        Assert.ThrowsAny<JsonException>(() => Mapper<int>.Stream(Json.From(trailing)).ToList());
        Assert.Equal("MapAll and Stream read the elements of a JSON array, and the document holds a JSON object. Use Map for a single value.",
            Assert.Throws<InvalidOperationException>(() => Mapper<Order>.MapAll(Json.From("""{"id":1}"""))).Message);
    }

    [Fact]
    public void JsonGoesStraightIntoABulkInsert()
    {
        using MemoryStream stream = new("""[{"id":1,"name":"Anvil"},{"id":2,"name":"Rope"}]"""u8.ToArray());

        long written = _connection.BulkInsert("Product", Mapper<Product>.Stream(Json.From(stream)));
        List<Product> back = _connection.Query<Product>("select * from Product order by Id");

        Assert.Equal(2, written);
        Assert.Equal(["Anvil", "Rope"], back.Select(product => product.Name));
    }

    [Fact]
    public void WritingAnObjectAndAList()
    {
        Order order = SampleOrder();

        string text = Mapper.Write(order, Json.ToText());
        string all = Mapper.WriteAll(new List<Order> { order, order }, Json.ToText());

        Assert.Equal("""{"Id":7,"Customer":"Ada","Address":{"City":"London","Street":"Main St"},"Total":25.5,"Placed":null,"Lines":[{"Product":"Anvil","Quantity":2},{"Product":"Rope","Quantity":1}]}""", text);
        Assert.Equal($"[{text},{text}]", all);
        Assert.Equal("5", Mapper.Write(5, Json.ToText()));
        Assert.Equal("""["a",null]""", Mapper.Write(new List<string?> { "a", null }, Json.ToText()));
    }

    [Fact]
    public void WritingInCamelCaseAsTheWebDefaultsDo()
    {
        Order order = SampleOrder();

        string text = Mapper.Write(order, Json.ToText(JsonTarget.Web));

        Assert.Equal("""{"id":7,"customer":"Ada","address":{"city":"London","street":"Main St"},"total":25.5,"placed":null,"lines":[{"product":"Anvil","quantity":2},{"product":"Rope","quantity":1}]}""", text);
        Assert.Equal(JsonSerializer.Serialize(order, new JsonSerializerOptions(JsonSerializerDefaults.Web)), text);
        Assert.Equal(JsonSerializer.Serialize(order), Mapper.Write(order, Json.ToText()));
    }

    [Fact]
    public void TheOptionsOfATarget()
    {
        Ticket ticket = new() { Id = 1, Status = Status.Paid, Rights = Rights.Read | Rights.Write };
        Order order = SampleOrder();

        JsonTarget names = new(null, enumNames: true);
        JsonTarget lean = new(JsonNamingPolicy.CamelCase, omitNulls: true);
        JsonTarget relaxed = new(null, encoder: JavaScriptEncoder.UnsafeRelaxedJsonEscaping);

        Assert.Equal("""{"Id":1,"Status":2,"Rights":3}""", Mapper.Write(ticket, Json.ToText()));
        Assert.Equal("""{"Id":1,"Status":"Paid","Rights":"Read, Write"}""", Mapper.Write(ticket, Json.ToText(names)));
        Assert.Equal("""{"id":7,"customer":"Ada","address":{"city":"London","street":"Main St"},"total":25.5,"lines":[{"product":"Anvil","quantity":2},{"product":"Rope","quantity":1}]}""", Mapper.Write(order, Json.ToText(lean)));
        Assert.Equal("\"a\\u003Cb\\u003E\\u00F8\"", Mapper.Write("a<b>ø", Json.ToText()));
        Assert.Equal("\"a<b>ø\"", Mapper.Write("a<b>ø", Json.ToText(relaxed)));
    }

    [Fact]
    public void TheFormsOfWriting()
    {
        Order order = SampleOrder();
        string text = Mapper.Write(order, Json.ToText());

        byte[] utf8 = Mapper.Write(order, Json.ToUtf8());

        using MemoryStream stream = new();
        Mapper.Write(order, Json.To(stream));

#if NET
        ArrayBufferWriter<byte> buffer = new();
        Mapper.Write(order, Json.To(buffer));
#endif

        using MemoryStream writer = new();
        using (Utf8JsonWriter json = new(writer))
        {
            Mapper.Write(order, JsonTarget.Default.To(json));
        }

        using MemoryStream indented = new();

        using (Utf8JsonWriter pretty = new(indented, new JsonWriterOptions { Indented = true }))
        {
            Mapper.Write(order, JsonTarget.Default.To(pretty));
        }

        Assert.Contains("  \"Id\": 7,", Encoding.UTF8.GetString(indented.ToArray()), StringComparison.Ordinal);
        Assert.Equal(text, Encoding.UTF8.GetString(utf8));
        Assert.Equal(text, Encoding.UTF8.GetString(stream.ToArray()));
#if NET
        Assert.Equal(text, Encoding.UTF8.GetString(buffer.WrittenSpan.ToArray()));
#endif
        Assert.Equal(text, Encoding.UTF8.GetString(writer.ToArray()));
        Assert.True(stream.CanWrite);
    }

    [Fact]
    public void ARowsAndATablesAreWritten()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name, Price from Item order by Id";

        using MemoryStream stream = new();

        using (DbDataReader reader = command.ExecuteReader())
        {
            Mapper.WriteAll(reader, Json.To(stream));
        }

        Assert.Equal("""[{"Id":1,"Name":"Anvil","Price":2.5},{"Id":2,"Name":null,"Price":4},{"Id":3,"Name":"Rope","Price":0.5}]""", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AReaderGoesToAStreamWithoutBlocking()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name, Price from Item order by Id";

        using MemoryStream response = new();

        using (DbDataReader reader = await command.ExecuteReaderAsync())
        {
            await Mapper.WriteAllAsync(reader, Json.To(response, JsonTarget.Web));
        }

        Assert.Equal("""[{"id":1,"name":"Anvil","price":2.5},{"id":2,"name":null,"price":4},{"id":3,"name":"Rope","price":0.5}]""", Encoding.UTF8.GetString(response.ToArray()));
        Assert.True(response.CanWrite);
    }

    [Fact]
    public async Task AnEmptyResultIsAnEmptyArray()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name, Price from Item where Id < 0";

        using MemoryStream response = new();

        using (DbDataReader reader = await command.ExecuteReaderAsync())
        {
            await Mapper.WriteAllAsync(reader, Json.To(response));
        }

        Assert.Equal("[]", Encoding.UTF8.GetString(response.ToArray()));
    }

    [Fact]
    public async Task ObjectsFromAnUnbufferedQueryGoToAStream()
    {
        using MemoryStream response = new();

        await Mapper.WriteAllAsync(_connection.QueryUnbufferedAsync<Product>("select Id, Name from Item order by Id"), Json.To(response));

        Assert.Equal("""[{"Id":1,"Name":"Anvil"},{"Id":2,"Name":null},{"Id":3,"Name":"Rope"}]""", Encoding.UTF8.GetString(response.ToArray()));
    }

    [Fact]
    public async Task WritingCanBeCancelledBetweenItems()
    {
        using MemoryStream response = new();
        using CancellationTokenSource cancel = new();
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Mapper.WriteAllAsync(_connection.QueryUnbufferedAsync<Product>("select Id, Name from Item"), Json.To(response), cancel.Token));

        Assert.True(response.CanWrite);
    }

    [Fact]
    public void ADerivedTargetKnowsMoreTypes()
    {
        MoneyTarget money = new();
        Price price = new() { Name = "Anvil", Cost = new Money(12.5m, "NOK") };

        Assert.Equal("""{"Name":"Anvil","Cost":"12.50 NOK"}""", Mapper.Write(price, Json.ToText(money)));
        Assert.Equal("\"3.00 USD\"", Mapper.Write(new Money(3m, "USD"), Json.ToText(money)));
    }

    [Fact]
    public void ANamingPolicyLeavesTheKeysOfADictionaryAlone()
    {
        Dictionary<string, int> counts = new() { ["FirstKey"] = 1 };

        Assert.Equal("""{"FirstKey":1}""", Mapper.Write(counts, Json.ToText(JsonTarget.Web)));
        Assert.Equal(JsonSerializer.Serialize(counts, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Mapper.Write(counts, Json.ToText(JsonTarget.Web)));
        Assert.Equal("""{"FirstKey":1}""", Mapper.Write(counts, Json.ToText()));
    }

    [Fact]
    public void ANullMemberIsLeftOutAndANullEntryOfADictionaryIsNot()
    {
        Dictionary<string, string?> entries = new() { ["a"] = "x", ["b"] = null };

        Assert.Equal("""{"a":"x","b":null}""", Mapper.Write(entries, Json.ToText()));
        Assert.Equal("""{"a":"x","b":null}""", Mapper.Write(entries, Json.ToText(new JsonTarget(null, omitNulls: true))));
        Assert.Equal("""{"a":"x","b":null}""", JsonSerializer.Serialize(entries, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));
    }

    [Fact]
    public void TheRoundTrip()
    {
        Order order = SampleOrder();

        Order? back = Mapper<Order>.Map(Json.From(Mapper.Write(order, Json.ToText())));

        Assert.Equal(Mapper.Write(order, Json.ToText()), Mapper.Write(back, Json.ToText()));
    }

    [Fact]
    public void AnElementIsReadAsJsonByTheMapperWithoutARegistration()
    {
        JsonElement element = JsonDocument.Parse(OrderText).RootElement;
        List<JsonElement> elements = [element, element];

        Order order = Mapper<Order>.Map(element)!;
        List<Order> orders = Mapper<Order>.MapAll(elements);
        Letter letter = Mapper<Letter>.Map(new Envelope { Number = 3, Payload = JsonDocument.Parse("""{"city":"Rome"}""").RootElement })!;

        Assert.Equal(7, order.Id);
        Assert.Equal(2, orders.Count);
        Assert.Equal("Rome", letter.Payload!.City);
    }
}
