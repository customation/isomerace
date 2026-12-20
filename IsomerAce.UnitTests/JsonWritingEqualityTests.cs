using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>
/// The text the library's JSON target writes, held against the text
/// <see cref="JsonSerializer"/> writes for the same model, on the System.Text.Json
/// of each framework.
/// </summary>
public sealed class JsonWritingEqualityTests
{
    private static readonly JsonSerializerOptions WebOptions = new(JsonSerializerDefaults.Web);

    public enum Color
    {
        Red,
        Green = 5,
        Blue = 10,
    }

    [Flags]
    public enum Rights
    {
        None = 0,
        Read = 1,
        Write = 2,
        All = 3,
    }

    public enum Wide : long
    {
        Small = 1,
        Large = 5_000_000_000,
    }

    public enum Narrow : byte
    {
        Low = 1,
        High = 200,
    }

    public enum Unsigned : ulong
    {
        Top = ulong.MaxValue,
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

        public DateTime Date { get; set; }

        public DateTimeOffset Moment { get; set; }

        public TimeSpan Span { get; set; }

        public byte[]? Bytes { get; set; }

        public Uri? Address { get; set; }

        public Version? Release { get; set; }

        public Color Color { get; set; }

        public Rights Rights { get; set; }

        public Wide Wide { get; set; }

        public Narrow Narrow { get; set; }

        public Unsigned Unsigned { get; set; }
#if NET
        public DateOnly Day { get; set; }

        public TimeOnly Clock { get; set; }
#endif
    }

    public sealed class Nullables
    {
        public bool? Flag { get; set; }

        public byte? Byte { get; set; }

        public sbyte? SByte { get; set; }

        public short? Short { get; set; }

        public ushort? UShort { get; set; }

        public int? Int { get; set; }

        public uint? UInt { get; set; }

        public long? Long { get; set; }

        public ulong? ULong { get; set; }

        public float? Float { get; set; }

        public double? Double { get; set; }

        public decimal? Decimal { get; set; }

        public char? Char { get; set; }

        public Guid? Guid { get; set; }

        public DateTime? Date { get; set; }

        public DateTimeOffset? Moment { get; set; }

        public TimeSpan? Span { get; set; }

        public Color? Color { get; set; }

        public Rights? Rights { get; set; }
#if NET
        public DateOnly? Day { get; set; }

        public TimeOnly? Clock { get; set; }
#endif
    }

    public sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public sealed class Line
    {
        public string? Product { get; set; }

        public int Quantity { get; set; }

        public decimal Price { get; set; }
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

    public sealed class Deep
    {
        public string? Name { get; set; }

        public Deep? Inner { get; set; }

        public Order? Order { get; set; }
    }

    public sealed class Collections
    {
        public int[] Array { get; set; } = [];

        public List<string?> Strings { get; set; } = [];

        public HashSet<int> Set { get; set; } = [];

        public IReadOnlyList<Line> Lines { get; set; } = [];

        public IEnumerable<double> Doubles { get; set; } = [];

        public int[][] Jagged { get; set; } = [];

        public List<List<string>> Nested { get; set; } = [];

        public List<Color> Colors { get; set; } = [];

        public List<int?> Maybe { get; set; } = [];

        public Line[]? Missing { get; set; }

        public byte[] Bytes { get; set; } = [];

        public List<byte> ByteList { get; set; } = [];

        public Queue<int> Queue { get; set; } = new();

        public Stack<int> Stack { get; set; } = new();

        public LinkedList<string> Linked { get; set; } = new();
    }

    public sealed class Dictionaries
    {
        public Dictionary<string, int> Counts { get; set; } = [];

        public Dictionary<string, string?> Names { get; set; } = [];

        public IDictionary<string, decimal> Prices { get; set; } = new Dictionary<string, decimal>();

        public IReadOnlyDictionary<string, bool> Flags { get; set; } = new Dictionary<string, bool>();

        public SortedDictionary<string, Line> Lines { get; set; } = [];

        public Dictionary<string, List<int>> Lists { get; set; } = [];

        public Dictionary<string, Dictionary<string, int>> Nested { get; set; } = [];

        public Dictionary<string, object?> Objects { get; set; } = [];

        public Dictionary<string, Color> Colors { get; set; } = [];

        public Dictionary<string, int?> Maybe { get; set; } = [];
    }

    public sealed class Objects
    {
        public object? Number { get; set; }

        public object? Text { get; set; }

        public object? Order { get; set; }

        public object? List { get; set; }

        public object? Nothing { get; set; }

        public object? Date { get; set; }

        public object? Color { get; set; }

        public object? Dictionary { get; set; }
    }

    public sealed class Elements
    {
        public JsonElement Number { get; set; }

        public JsonElement Text { get; set; }

        public JsonElement Object { get; set; }

        public JsonElement Array { get; set; }

        public JsonElement? Maybe { get; set; }

        public JsonElement? Absent { get; set; }

        public List<JsonElement> List { get; set; } = [];
    }

    public struct Point
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    public sealed class Structs
    {
        public Point Point { get; set; }

        public Point? Maybe { get; set; }

        public Point? Absent { get; set; }

        public List<Point> Points { get; set; } = [];
    }

    public sealed record Person(string Name, int Age, DateTime Born);

    public sealed class Tree
    {
        public int Value { get; set; }

        public List<Tree> Children { get; set; } = [];
    }

    public sealed class ReadOnly
    {
        public int Id { get; set; } = 7;

        public string Label => "label-" + Id;

        public int Twice => Id * 2;
    }

    public sealed class Naming
    {
        public int ID { get; set; }

        public string? URLValue { get; set; }

        public string? FirstName { get; set; }

        public string? lowerStart { get; set; }

        public string? _underscore { get; set; }

        public string? X { get; set; }

        public string? HTMLText { get; set; }

        public int A1B2 { get; set; }
    }

    private static void Same<T>(T value)
    {
        Assert.Equal(JsonSerializer.Serialize(value), Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(value, WebOptions), Mapper.Write(value, Json.ToText(Writing.Web)));
    }

    private static readonly string[] Texts =
    [
        "", " ", "plain", "with \"quotes\" and \\ backslash", "tab\there", "new\nline\r\n", "\u0001\u001f\u007f", "<script>alert('x')</script>",
        "a&b+c=d", "æøå ÆØÅ", "日本語のテキスト", "emoji \U0001F600 pair", "lone \uD800 surrogate", "\u2028\u2029", "\u00A0nbsp", "`~!@#$%^*()",
        "http://example.com/?a=1&b=2", new string('x', 1000), "\u0000",
    ];

    internal static Scalars RandomScalars(Random random)
    {
        byte[] eight = new byte[8];
        byte[] four = new byte[4];
        byte[] bytes = new byte[random.Next(0, 20)];

        random.NextBytes(bytes);
        random.NextBytes(eight);
        random.NextBytes(four);

        double ratio = BitConverter.ToDouble(eight, 0);
        float single = BitConverter.ToSingle(four, 0);

        if (double.IsNaN(ratio) || double.IsInfinity(ratio))
        {
            ratio = random.NextDouble() * 1e6;
        }

        if (float.IsNaN(single) || float.IsInfinity(single))
        {
            single = (float)(random.NextDouble() * 1e3);
        }

        byte[] guid = new byte[16];
        random.NextBytes(guid);

        long ticks = (long)(random.NextDouble() * (DateTime.MaxValue.Ticks - 1));
        TimeSpan offset = TimeSpan.FromMinutes(random.Next(-14 * 60, 14 * 60 + 1));
        DateTimeKind kind = (DateTimeKind)random.Next(0, 3);

        return new Scalars
        {
            Flag = random.Next(2) == 1,
            Byte = (byte)random.Next(256),
            SByte = (sbyte)random.Next(-128, 128),
            Short = (short)random.Next(short.MinValue, short.MaxValue + 1),
            UShort = (ushort)random.Next(ushort.MaxValue + 1),
            Int = random.Next(int.MinValue, int.MaxValue),
            UInt = (uint)random.Next(int.MinValue, int.MaxValue) ^ (uint)random.Next(),
            Long = BitConverter.ToInt64(eight, 0),
            ULong = (ulong)BitConverter.ToInt64(eight, 0) * 31,
            Float = single,
            Double = ratio,
            Decimal = new decimal(random.Next(), random.Next(), random.Next(0, 1000), random.Next(2) == 1, (byte)random.Next(0, 29)),
            Text = random.Next(5) == 0 ? null : Texts[random.Next(Texts.Length)] + random.Next(),
            Char = "<>&'\"\\é日 a"[random.Next(10)],
            Guid = new Guid(guid),
            Date = new DateTime(ticks, kind),
            Moment = new DateTimeOffset(new DateTime(Math.Min(Math.Max(ticks, TimeSpan.FromHours(15).Ticks), DateTime.MaxValue.Ticks - TimeSpan.FromHours(15).Ticks)), offset),
            Span = TimeSpan.FromTicks((long)(random.NextDouble() * long.MaxValue) * (random.Next(2) == 1 ? 1 : -1)),
            Bytes = random.Next(4) == 0 ? null : bytes,
            Address = random.Next(3) == 0 ? null : new Uri("http://example.com/p" + random.Next() + "?q=é&r=<>"),
            Release = random.Next(3) == 0 ? null : new Version(random.Next(10), random.Next(10), random.Next(100), random.Next(100)),
            Color = (Color)random.Next(0, 12),
            Rights = (Rights)random.Next(0, 6),
            Wide = (Wide)(long)(random.NextDouble() * 1e10),
            Narrow = (Narrow)random.Next(256),
            Unsigned = (Unsigned)(ulong)BitConverter.ToInt64(eight, 0),
#if NET
            Day = DateOnly.FromDateTime(new DateTime(ticks)),
            Clock = new TimeOnly((long)(random.NextDouble() * (TimeSpan.TicksPerDay - 1))),
#endif
        };
    }

    [Fact]
    public void ScalarsMatchTheSerializerForSeededRandomValues()
    {
        Random random = new(20261217);

        for (int index = 0; index < 400; index++)
        {
            Same(RandomScalars(random));
        }
    }

    [Fact]
    public void ScalarsMatchTheSerializerAtTheEdges()
    {
        Same(new Scalars());
        Same(new Scalars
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
            Double = double.MaxValue,
            Decimal = decimal.MinValue,
            Text = "<&>",
            Char = '"',
            Guid = Guid.NewGuid(),
            Date = DateTime.MaxValue,
            Moment = DateTimeOffset.MaxValue,
            Span = TimeSpan.MinValue,
            Bytes = [0, 255],
            Address = new Uri("/relative/é?x=1", UriKind.Relative),
            Release = new Version(1, 2),
            Color = (Color)99,
            Rights = (Rights)7,
            Wide = Wide.Large,
            Narrow = Narrow.High,
            Unsigned = Unsigned.Top,
        });
        Same(new Scalars { Float = float.Epsilon, Double = double.Epsilon, Decimal = decimal.MaxValue, Date = DateTime.MinValue, Moment = DateTimeOffset.MinValue, Span = TimeSpan.MaxValue });
        Same(new Scalars { Float = -0f, Double = -0d, Decimal = -0.00m, Span = TimeSpan.FromTicks(1) });
        Same(new Scalars { Float = 1.1f, Double = 1e21, Decimal = 1.10m, Date = new DateTime(2026, 12, 17, 10, 30, 0, 123, DateTimeKind.Utc).AddTicks(4567) });
        Same(new Scalars { Float = 1e-7f, Double = 1e-7, Decimal = 0.0000001m, Span = new TimeSpan(5, 4, 3, 2, 1) });
        Same(new Scalars { Float = 123456789f, Double = 0.1 + 0.2, Decimal = 79228162514264337593543950335m, Span = TimeSpan.FromDays(-1.5) });
        Same(new Scalars { Moment = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5.5)), Date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local) });
    }

    [Fact]
    public void NullablesMatchTheSerializer()
    {
        Same(new Nullables());
        Same(new Nullables
        {
            Flag = false,
            Byte = 1,
            SByte = -1,
            Short = -2,
            UShort = 2,
            Int = -3,
            UInt = 3,
            Long = -4,
            ULong = 4,
            Float = 1.5f,
            Double = 2.5,
            Decimal = 3.50m,
            Char = 'c',
            Guid = new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"),
            Date = new DateTime(2020, 2, 29),
            Moment = new DateTimeOffset(2020, 2, 29, 1, 2, 3, TimeSpan.FromHours(2)),
            Span = TimeSpan.FromMinutes(90),
            Color = Color.Blue,
            Rights = Rights.Read | Rights.Write,
#if NET
            Day = new DateOnly(2026, 12, 17),
            Clock = new TimeOnly(23, 59, 59, 999),
#endif
        });
    }

#if NET
    [Fact]
    public void DateOnlyAndTimeOnlyMatchTheSerializer()
    {
        foreach (string time in new[] { "00:00:00", "00:00:00.0000001", "12:30:45.5", "23:59:59.9999999", "01:02:03.0010000" })
        {
            TimeOnly clock = TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(JsonSerializer.Serialize(clock), Mapper.Write(clock, Json.ToText(Writing.Default)));
            Assert.Equal(JsonSerializer.Serialize(new { Clock = clock }), Mapper.Write(new { Clock = clock }, Json.ToText(Writing.Default)));
        }

        foreach (DateOnly day in new[] { DateOnly.MinValue, DateOnly.MaxValue, new DateOnly(2024, 2, 29) })
        {
            Assert.Equal(JsonSerializer.Serialize(day), Mapper.Write(day, Json.ToText(Writing.Default)));
            Assert.Equal(JsonSerializer.Serialize(new { Day = day }), Mapper.Write(new { Day = day }, Json.ToText(Writing.Default)));
        }
    }
#endif

    [Fact]
    public void StringsMatchTheSerializer()
    {
        foreach (string text in Texts)
        {
            Same(new Address { City = text, Street = text });
            Assert.Equal(JsonSerializer.Serialize(text), Mapper.Write(text, Json.ToText(Writing.Default)));
        }
    }

    [Fact]
    public void ObjectsAndNestedObjectsMatchTheSerializer()
    {
        Order order = new()
        {
            Id = 7,
            Customer = "Ada",
            Address = new Address { City = "London", Street = "Main St" },
            Total = 25.5m,
            Lines = [new Line { Product = "Anvil", Quantity = 2, Price = 10m }, new Line { Product = "Rope", Quantity = 1, Price = 5.5m }],
        };

        Same(order);
        Same(new Order());
        Same(new Order { Placed = new DateTime(2026, 1, 1), Lines = [] });
        Same(new Deep { Name = "a", Inner = new Deep { Name = "b", Inner = new Deep { Name = "c", Inner = new Deep { Name = "d", Order = order } } } });
        Same(new Deep());
        Same(new Tree { Value = 1, Children = [new Tree { Value = 2, Children = [new Tree { Value = 4 }] }, new Tree { Value = 3 }] });
    }

    [Fact]
    public void RecordsStructsAndReadOnlyMembersMatchTheSerializer()
    {
        Same(new Person("Ada", 36, new DateTime(1815, 12, 10)));
        Same(new Structs { Point = new Point { X = 1, Y = 2 }, Maybe = new Point { X = 3 }, Points = [new Point { X = 5 }, default] });
        Same(new Structs());
        Same(new ReadOnly());
        Same(new KeyValuePair<string, int>("k", 1));
    }

    [Fact]
    public void NamesNeedingNoCaseChangeAndCamelCaseMatchTheSerializer()
    {
        Same(new Naming { ID = 1, URLValue = "u", FirstName = "f", lowerStart = "l", _underscore = "_", X = "x", HTMLText = "h", A1B2 = 3 });
    }

    [Fact]
    public void CollectionsMatchTheSerializer()
    {
        Same(new Collections());
        Same(new Collections
        {
            Array = [3, 1, 2],
            Strings = ["a", null, "<b>"],
            Set = [5, 1, 3],
            Lines = [new Line { Product = "x", Quantity = 1 }, new Line()],
            Doubles = [1.5, 2.25, 1e30],
            Jagged = [[1], [], [2, 3]],
            Nested = [["a", "b"], [], ["c"]],
            Colors = [Color.Red, Color.Blue, (Color)3],
            Maybe = [1, null, 3],
            Bytes = [1, 2, 3],
            ByteList = [1, 2, 3],
            Queue = new Queue<int>([1, 2, 3]),
            Stack = new Stack<int>([1, 2, 3]),
            Linked = new LinkedList<string>(["x", "y"]),
        });
    }

    [Fact]
    public void RootsOfEveryKindMatchTheSerializer()
    {
        Assert.Equal(JsonSerializer.Serialize(5), Mapper.Write(5, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize("a\"b"), Mapper.Write("a\"b", Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(true), Mapper.Write(true, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(1.5m), Mapper.Write(1.5m, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(Color.Green), Mapper.Write(Color.Green, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new Guid("0f8fad5b-d9cb-469f-a165-70867728950e")), Mapper.Write(new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"), Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new[] { 1, 2 }), Mapper.Write(new[] { 1, 2 }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new List<string?> { "a", null }), Mapper.Write(new List<string?> { "a", null }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new[] { 1, 2 }), Mapper.WriteAll(new[] { 1, 2 }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new byte[] { 1, 2 }), Mapper.Write(new byte[] { 1, 2 }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new List<Order> { new() { Id = 1 }, new() { Id = 2 } }), Mapper.WriteAll(new List<Order> { new() { Id = 1 }, new() { Id = 2 } }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new List<Order>()), Mapper.WriteAll(new List<Order>(), Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new List<Order> { new() { Id = 1 } }, WebOptions), Mapper.Write(new List<Order> { new() { Id = 1 } }, Json.ToText(Writing.Web)));
        Assert.Equal(JsonSerializer.Serialize(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }), Mapper.Write(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize<object>(new Order { Id = 3 }), Mapper.Write((object)new Order { Id = 3 }, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new[] { new[] { 1 }, [2, 3] }), Mapper.Write(new[] { new[] { 1 }, [2, 3] }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void DictionariesWithStringKeysMatchTheSerializer()
    {
        Same(new Dictionaries());
        Same(new Dictionaries
        {
            Counts = new Dictionary<string, int> { ["one"] = 1, ["two"] = 2, ["<key>"] = 3, ["é"] = 4, [""] = 5 },
            Names = new Dictionary<string, string?> { ["a"] = "x", ["b"] = null },
            Prices = new Dictionary<string, decimal> { ["p"] = 1.50m },
            Flags = new Dictionary<string, bool> { ["f"] = true },
            Lines = new SortedDictionary<string, Line> { ["z"] = new Line { Product = "z" }, ["a"] = new Line { Product = "a" } },
            Lists = new Dictionary<string, List<int>> { ["l"] = [1, 2], ["e"] = [] },
            Nested = new Dictionary<string, Dictionary<string, int>> { ["outer"] = new Dictionary<string, int> { ["inner"] = 1 } },
            Objects = new Dictionary<string, object?> { ["n"] = 1, ["s"] = "t", ["o"] = new Address { City = "c" }, ["x"] = null, ["l"] = new List<int> { 1 }, ["d"] = new DateTime(2020, 1, 1) },
            Colors = new Dictionary<string, Color> { ["c"] = Color.Green },
            Maybe = new Dictionary<string, int?> { ["a"] = 1, ["b"] = null },
        });
        Same(new Dictionary<string, Dictionary<string, List<Line>>> { ["a"] = new() { ["b"] = [new Line { Product = "p" }] } });
        Same(new Dictionary<string, object?> { ["a"] = null, ["b"] = new Dictionary<string, object?> { ["c"] = new[] { 1, 2 } } });
        Same(new Dictionary<string, int>());
    }

    [Fact]
    public void MembersDeclaredAsObjectAreWrittenAsTheClassTheyHold()
    {
        Same(new Objects());
        Same(new Objects
        {
            Number = 5,
            Text = "t",
            Order = new Order { Id = 9, Customer = "c" },
            List = new List<object?> { 1, "a", null, new Address { City = "x" } },
            Date = new DateTime(2020, 1, 1),
            Color = Color.Green,
        });
        Same(new Objects { Dictionary = new Dictionary<string, int> { ["k"] = 1 } });
    }

    [Fact]
    public void JsonElementsMatchTheSerializer()
    {
        using JsonDocument number = JsonDocument.Parse("1.50");
        using JsonDocument text = JsonDocument.Parse("\"a<b\"");
        using JsonDocument obj = JsonDocument.Parse("{ \"a\" : [1, 2.0, null, true], \"b\": {\"c\": \"d\"} }");
        using JsonDocument array = JsonDocument.Parse("[ ]");

        Elements elements = new()
        {
            Number = number.RootElement,
            Text = text.RootElement,
            Object = obj.RootElement,
            Array = array.RootElement,
            Maybe = obj.RootElement,
            List = [number.RootElement, text.RootElement, obj.RootElement],
        };

        Same(elements);
        Assert.Equal(JsonSerializer.Serialize(obj.RootElement), Mapper.Write(obj.RootElement, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new[] { number.RootElement, text.RootElement }), Mapper.Write(new[] { number.RootElement, text.RootElement }, Json.ToText(Writing.Default)));
    }

    [Fact]
    public void ManyModelsOfOneKindInAListMatchTheSerializer()
    {
        Random random = new(7);
        List<Scalars> list = [.. Enumerable.Range(0, 50).Select(_ => RandomScalars(random))];

        Assert.Equal(JsonSerializer.Serialize(list), Mapper.Write(list, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(list), Mapper.WriteAll(list, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(list, WebOptions), Mapper.WriteAll(list, Json.ToText(Writing.Web)));
    }

    [Fact]
    public void AnonymousTypesMatchTheSerializer()
    {
        Same(new { Id = 1, Name = "n", Tags = new[] { "a", "b" }, Inner = new { Flag = true, When = new DateTime(2020, 1, 1) } });
    }

    [Fact]
    public void ANumberThatIsNotFiniteThrowsAsTheWriterDoes()
    {
        ArgumentException ours = Assert.ThrowsAny<ArgumentException>(() => Mapper.Write(new Scalars { Double = double.NaN }, Json.ToText(Writing.Default)));
        ArgumentException theirs = Assert.ThrowsAny<ArgumentException>(() => JsonSerializer.Serialize(new Scalars { Double = double.NaN }));

        Assert.Equal(theirs.GetType(), ours.GetType());
        Assert.ThrowsAny<ArgumentException>(() => Mapper.Write(new Scalars { Float = float.PositiveInfinity }, Json.ToText(Writing.Default)));
        Assert.ThrowsAny<ArgumentException>(() => Mapper.Write(double.NegativeInfinity, Json.ToText(Writing.Default)));
    }
}
