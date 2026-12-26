using System.Collections;
using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>What the library's JSON target writes, read back by its JSON source, and JSON through the other targets and sources.</summary>
public sealed class JsonRoundTripTests
{
    public sealed class Catalogue
    {
        public string? Title { get; set; }

        public Dictionary<string, int> Counts { get; set; } = [];

        public Dictionary<string, List<JsonWritingEqualityTests.Line>> Lines { get; set; } = [];

        public List<JsonWritingEqualityTests.Order> Orders { get; set; } = [];

        public JsonWritingEqualityTests.Tree? Tree { get; set; }

        public int[][] Jagged { get; set; } = [];

        public HashSet<string> Tags { get; set; } = [];

        public JsonWritingEqualityTests.Color[] Colors { get; set; } = [];

        public JsonWritingEqualityTests.Person? Person { get; set; }

        public JsonWritingEqualityTests.Point Point { get; set; }

        public JsonWritingEqualityTests.Point? Corner { get; set; }
    }

    /// <summary>Every public value of the two, one by one: what a value holds, not whether it is the same object.</summary>
    private static void SameValues(object? expected, object? actual, string path)
    {
        if (expected is null || actual is null)
        {
            Assert.True(expected is null && actual is null, path + ": one is null");
            return;
        }

        Type type = expected.GetType();
        Assert.Equal(type, actual.GetType());

        if (type.IsPrimitive || type.IsEnum || expected is string or decimal or DateTime or DateTimeOffset or TimeSpan or Guid or Uri or Version
#if NET
            or DateOnly or TimeOnly
#endif
            )
        {
            // The message is made for a failure alone: a culture need not have a calendar with every date.
            if (!Equals(expected, actual))
            {
                Assert.Fail(path + ": " + expected + " != " + actual);
            }
        }
        else if (expected is byte[] bytes)
        {
            Assert.Equal(bytes, (byte[])actual);
        }
        else if (expected is IDictionary dictionary)
        {
            IDictionary other = (IDictionary)actual;

            Assert.Equal(dictionary.Count, other.Count);

            foreach (DictionaryEntry entry in dictionary)
            {
                Assert.True(other.Contains(entry.Key), path + ": key " + entry.Key);
                SameValues(entry.Value, other[entry.Key], path + "[" + entry.Key + "]");
            }
        }
        else if (expected is IEnumerable sequence)
        {
            List<object?> left = [.. sequence.Cast<object?>()];
            List<object?> right = [.. ((IEnumerable)actual).Cast<object?>()];

            Assert.True(left.Count == right.Count, path + ": count " + left.Count + " != " + right.Count);

            for (int index = 0; index < left.Count; index++)
            {
                SameValues(left[index], right[index], path + "[" + index + "]");
            }
        }
        else
        {
            foreach (System.Reflection.PropertyInfo property in type.GetProperties().Where(property => property.GetIndexParameters().Length == 0 && property.CanRead))
            {
                SameValues(property.GetValue(expected), property.GetValue(actual), path + "." + property.Name);
            }
        }
    }

    private static T RoundTrip<T>(T value)
    {
        string text = Mapper.Write(value, Json.ToText());
        T? back = Mapper<T>.Map(Json.From(text));

        Assert.NotNull(back);
        SameValues(value, back, typeof(T).Name);
        Assert.Equal(text, Mapper.Write(back, Json.ToText()));
        return back;
    }

    private static JsonWritingEqualityTests.Scalars Scalars(Random random)
    {
        JsonWritingEqualityTests.Scalars scalars = JsonWritingEqualityTests.RandomScalars(random);

        // A time in the local zone may not exist there, and a lone surrogate is not text.
        scalars.Date = DateTime.SpecifyKind(scalars.Date, random.Next(2) == 0 ? DateTimeKind.Utc : DateTimeKind.Unspecified);
        scalars.Text = scalars.Text?.Replace('\uD800', '?');
        return scalars;
    }

    [Fact]
    public void SeededRandomValuesOfEveryScalarTypeComeBackAsTheyWere()
    {
        Random random = new(20261218);

        for (int index = 0; index < 300; index++)
        {
            RoundTrip(Scalars(random));
        }
    }

    [Fact]
    public void ScalarsAtTheirEdgesComeBackAsTheyWere()
    {
        RoundTrip(new JsonWritingEqualityTests.Scalars());
        RoundTrip(new JsonWritingEqualityTests.Scalars
        {
            Flag = true,
            Byte = byte.MaxValue,
            SByte = sbyte.MinValue,
            Short = short.MinValue,
            UShort = ushort.MaxValue,
            Int = int.MinValue,
            UInt = uint.MaxValue,
            Long = long.MinValue,
            ULong = ulong.MaxValue,
            Float = float.MaxValue,
            Double = double.Epsilon,
            Decimal = decimal.MinValue,
            Text = "<&>\"\\\n\u2028",
            Char = '"',
            Guid = Guid.NewGuid(),
            Date = DateTime.MaxValue,
            Moment = DateTimeOffset.MaxValue,
            Span = TimeSpan.MinValue,
            Bytes = [0, 255],
            Address = new Uri("http://example.com/a?b=é"),
            Release = new Version(1, 2, 3, 4),
            Color = JsonWritingEqualityTests.Color.Blue,
            Rights = JsonWritingEqualityTests.Rights.All,
            Wide = JsonWritingEqualityTests.Wide.Large,
            Narrow = JsonWritingEqualityTests.Narrow.High,
            Unsigned = JsonWritingEqualityTests.Unsigned.Top,
        });
    }

    [Fact]
    public void NullablesComeBackAsTheyWere()
    {
        RoundTrip(new JsonWritingEqualityTests.Nullables());
        RoundTrip(new JsonWritingEqualityTests.Nullables
        {
            Flag = false,
            Byte = 1,
            Int = -3,
            Long = -4,
            Float = 1.5f,
            Double = 2.5,
            Decimal = 3.50m,
            Char = 'c',
            Guid = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"),
            Date = new DateTime(2020, 2, 29, 1, 2, 3, DateTimeKind.Utc),
            Moment = new DateTimeOffset(2020, 2, 29, 1, 2, 3, TimeSpan.FromHours(2)),
            Span = TimeSpan.FromMinutes(90),
            Color = JsonWritingEqualityTests.Color.Blue,
            Rights = JsonWritingEqualityTests.Rights.Read | JsonWritingEqualityTests.Rights.Write,
#if NET
            Day = new DateOnly(2026, 12, 17),
            Clock = new TimeOnly(23, 59, 59, 999),
#endif
        });
    }

    [Fact]
    public void AnObjectGraphComesBackAsItWas()
    {
        JsonWritingEqualityTests.Order order = new()
        {
            Id = 7,
            Customer = "Ada",
            Address = new JsonWritingEqualityTests.Address { City = "London", Street = "Main St" },
            Total = 25.5m,
            Placed = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Lines = [new JsonWritingEqualityTests.Line { Product = "Anvil", Quantity = 2, Price = 10m }, new JsonWritingEqualityTests.Line { Product = "Rope", Quantity = 1, Price = 5.5m }],
        };

        RoundTrip(order);
        RoundTrip(new JsonWritingEqualityTests.Order());
        RoundTrip(new JsonWritingEqualityTests.Deep { Name = "a", Inner = new JsonWritingEqualityTests.Deep { Name = "b", Inner = new JsonWritingEqualityTests.Deep { Name = "c", Order = order } } });
        RoundTrip(new JsonWritingEqualityTests.Tree { Value = 1, Children = [new JsonWritingEqualityTests.Tree { Value = 2, Children = [new JsonWritingEqualityTests.Tree { Value = 4 }] }, new JsonWritingEqualityTests.Tree { Value = 3 }] });
    }

    [Fact]
    public void ACatalogueOfEveryShapeComesBackAsItWas()
    {
        JsonWritingEqualityTests.Order order = new() { Id = 1, Customer = "c", Lines = [new JsonWritingEqualityTests.Line { Product = "p", Quantity = 3 }] };

        Catalogue catalogue = new()
        {
            Title = "Spring <2027> é",
            Counts = new Dictionary<string, int> { ["a"] = 1, ["B b"] = 2, [""] = 3, ["é<>"] = 4 },
            Lines = new Dictionary<string, List<JsonWritingEqualityTests.Line>> { ["x"] = [new JsonWritingEqualityTests.Line { Product = "p" }], ["empty"] = [] },
            Orders = [order, new JsonWritingEqualityTests.Order()],
            Tree = new JsonWritingEqualityTests.Tree { Value = 1, Children = [new JsonWritingEqualityTests.Tree { Value = 2 }] },
            Jagged = [[1, 2], [], [3]],
            Tags = ["a", "b"],
            Colors = [JsonWritingEqualityTests.Color.Blue, JsonWritingEqualityTests.Color.Red],
            Person = new JsonWritingEqualityTests.Person("Ada", 36, new DateTime(1815, 12, 10, 0, 0, 0, DateTimeKind.Utc)),
            Point = new JsonWritingEqualityTests.Point { X = 1, Y = 2 },
            Corner = new JsonWritingEqualityTests.Point { X = 3, Y = 4 },
        };

        RoundTrip(catalogue);
        RoundTrip(new Catalogue());
    }

    [Fact]
    public void AnObjectWrittenWithACamelCaseTargetIsReadBySourceDefault()
    {
        JsonWritingEqualityTests.Order order = new() { Id = 7, Customer = "Ada", Address = new JsonWritingEqualityTests.Address { City = "London" }, Total = 25.5m };
        string text = Mapper.Write(order, Json.ToText(Writing.Web));

        Assert.StartsWith("{\"id\":7,\"customer\":\"Ada\"", text);
        SameValues(order, Mapper<JsonWritingEqualityTests.Order>.Map(Json.From(text)), "Order");
    }

    [Fact]
    public void AListOfObjectsComesBackThroughMapAndMapAll()
    {
        List<JsonWritingEqualityTests.Order> orders = [.. Enumerable.Range(1, 40).Select(id => new JsonWritingEqualityTests.Order { Id = id, Customer = "c" + id, Total = id / 8m })];
        string text = Mapper.WriteAll(orders, Json.ToText());

        SameValues(orders, Mapper<List<JsonWritingEqualityTests.Order>>.Map(Json.From(text)), "orders");
        SameValues(orders, Mapper<JsonWritingEqualityTests.Order>.MapAll(Json.From(text)), "orders");

        using MemoryStream stream = new();
        Mapper.WriteAll(orders, Json.To(stream));
        stream.Position = 0;
        SameValues(orders, Mapper<JsonWritingEqualityTests.Order>.Stream(Json.From(stream)).ToList(), "orders");
    }

    [Fact]
    public void ADocumentIsReadAndWrittenAgainAsItIs()
    {
        const string text = "{\"a\":[1,2.50,\"x\",null,{\"b\":true}],\"c\":{}}";

        JsonElement element = Mapper<JsonElement>.Map(Json.From(text));

        Assert.Equal(text, Mapper.Write(element, Json.ToText()));
        Assert.Equal(text, Mapper.Write(Mapper<object>.Map(Json.From(text)), Json.ToText()));
    }

    public sealed class Product
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public decimal Price { get; set; }

        public bool Active { get; set; }
    }

    [Fact]
    public void JsonIsWrittenToAnotherTarget()
    {
        const string text = "[{\"id\":1,\"name\":\"Anvil, large\",\"price\":2.5,\"active\":true},{\"id\":2,\"price\":4}]";
        CsvTarget csv = new();

        Assert.Equal("1,\"Anvil, large\",2.5,true\n", csv.Lines(Mapper<Product>.Map(Json.From("{\"id\":1,\"name\":\"Anvil, large\",\"price\":2.5,\"active\":true}"))));
        Assert.Equal("1,\"Anvil, large\",2.5,true\n2,,4,false\n", csv.LinesOfAll(Mapper<Product>.MapAll(Json.From(text))));
        Assert.Equal("[{\"Id\":1,\"Name\":\"Anvil, large\",\"Price\":2.5,\"Active\":true},{\"Id\":2,\"Name\":null,\"Price\":4,\"Active\":false}]", Mapper.WriteAll(Mapper<Product>.MapAll(Json.From(text)), Json.ToText()));
    }

    [Fact]
    public void AReaderIsWrittenAsJsonAndReadBackAsObjects()
    {
        DataTable table = new("Products");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Columns.Add("Active", typeof(bool));

        for (int id = 1; id <= 50; id++)
        {
            table.Rows.Add(id, id % 5 == 0 ? DBNull.Value : "Product " + id, id * 1.25m, id % 2 == 0);
        }

        List<Product> direct;

        using (DbDataReader reader = table.CreateDataReader())
        {
            direct = Mapper<Product>.MapAll(reader);
        }

        using MemoryStream stream = new();

        using (DbDataReader reader = table.CreateDataReader())
        {
            Mapper.WriteAll(reader, Json.To(stream));
        }

        Assert.Equal(Encoding.UTF8.GetBytes(Mapper.WriteAll(table, Json.ToText())), stream.ToArray());

        stream.Position = 0;
        List<Product> through = Mapper<Product>.Stream(Json.From(stream)).ToList();

        Assert.Equal(50, through.Count);
        SameValues(direct, through, "products");
    }

    [Fact]
    public async Task AReaderIsStreamedAsJsonAndReadBackAsObjectsAsynchronously()
    {
        DataTable table = new("Products");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Columns.Add("Active", typeof(bool));

        for (int id = 1; id <= 3_000; id++)
        {
            table.Rows.Add(id, "Product " + id, id * 1.25m, id % 2 == 0);
        }

        using MemoryStream stream = new();

        using (DbDataReader reader = table.CreateDataReader())
        {
            await Mapper.WriteAllAsync(reader, Json.To(stream));
        }

        stream.Position = 0;

        List<Product> through = [];

        await foreach (Product product in Mapper<Product>.StreamAsync(Json.From(stream)))
        {
            through.Add(product);
        }

        List<Product> direct;

        using (DbDataReader reader = table.CreateDataReader())
        {
            direct = Mapper<Product>.MapAll(reader);
        }

        SameValues(direct, through, "products");
    }
}
