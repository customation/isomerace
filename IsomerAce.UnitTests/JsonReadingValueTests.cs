using System.Data;
using System.Globalization;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>Reading single values and names through the library's JSON source.</summary>
public sealed class JsonReadingValueTests
{
    private static readonly JsonSource Source = new();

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
    }

    public sealed class Nullables
    {
        public bool? Flag { get; set; } = true;

        public byte? Byte { get; set; } = 1;

        public sbyte? SByte { get; set; } = 1;

        public short? Short { get; set; } = 1;

        public ushort? UShort { get; set; } = 1;

        public int? Int { get; set; } = 1;

        public uint? UInt { get; set; } = 1;

        public long? Long { get; set; } = 1;

        public ulong? ULong { get; set; } = 1;

        public float? Float { get; set; } = 1;

        public double? Double { get; set; } = 1;

        public decimal? Decimal { get; set; } = 1;

        public char? Char { get; set; } = 'x';

        public Guid? Guid { get; set; } = System.Guid.Empty;

        public DateTime? DateTime { get; set; } = System.DateTime.MinValue;

        public DateTimeOffset? DateTimeOffset { get; set; } = System.DateTimeOffset.MinValue;

        public TimeSpan? TimeSpan { get; set; } = System.TimeSpan.Zero;

#if NET
        public DateOnly? DateOnly { get; set; } = System.DateOnly.MinValue;

        public TimeOnly? TimeOnly { get; set; } = System.TimeOnly.MinValue;
#endif
    }

    public sealed class Defaults
    {
        public string Name { get; set; } = "none";

        public int Level { get; set; } = 5;

        public bool Active { get; set; } = true;

        public List<string> Tags { get; set; } = ["x"];

        public Inner? Home { get; set; } = new() { City = "start" };
    }

    public sealed class Inner
    {
        public string? City { get; set; }
    }

    public sealed record Point(int X, int Y);

    public sealed record Shape(string Name, int Sides = 3, Inner? Where = null);

    public struct Pair
    {
        public int First { get; set; }

        public string? Second { get; set; }
    }

    public sealed class Fields
    {
        public int Number;

        public string? Label;
    }

    public sealed class InitOnly
    {
        public int Number { get; init; }

        public string? Label { get; init; }
    }

    public sealed class Aliased
    {
        [SourceName("full_name")]
        [SourceName("alias")]
        public string? Name { get; set; }

        public int Age { get; set; }
    }

    public sealed class Names
    {
        public string? FirstName { get; set; }
    }

    private const string ScalarJson = """
        {
          "flag": true, "byte": 255, "sByte": -128, "short": -32768, "uShort": 65535, "int": -2147483648,
          "uInt": 4294967295, "long": -9223372036854775808, "uLong": 18446744073709551615,
          "float": 1.5, "double": 0.1, "decimal": 79228162514264337593543950335, "text": "a \"quoted\" å text",
          "char": "x", "guid": "6f9619ff-8b86-d011-b42d-00c04fc964ff", "dateTime": "1815-12-10T13:45:30.1234567",
          "dateTimeOffset": "1815-12-10T13:45:30+02:00", "timeSpan": "-1.02:03:04.5", "bytes": "AQID/w==",
          "uri": "https://example.org/a?b=c", "version": "1.2.3.4", "dateOnly": "2026-12-17", "timeOnly": "13:45:30.5"
        }
        """;

    [Fact]
    public void EveryListedTypeIsReadFromItsJsonForm()
    {
        Scalars read = Mapper<Scalars>.Map(Json.From(ScalarJson, Source))!;

        Assert.True(read.Flag);
        Assert.Equal(byte.MaxValue, read.Byte);
        Assert.Equal(sbyte.MinValue, read.SByte);
        Assert.Equal(short.MinValue, read.Short);
        Assert.Equal(ushort.MaxValue, read.UShort);
        Assert.Equal(int.MinValue, read.Int);
        Assert.Equal(uint.MaxValue, read.UInt);
        Assert.Equal(long.MinValue, read.Long);
        Assert.Equal(ulong.MaxValue, read.ULong);
        Assert.Equal(1.5f, read.Float);
        Assert.Equal(0.1, read.Double);
        Assert.Equal(decimal.MaxValue, read.Decimal);
        Assert.Equal("a \"quoted\" å text", read.Text);
        Assert.Equal('x', read.Char);
        Assert.Equal(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), read.Guid);
        Assert.Equal(new DateTime(1815, 12, 10, 13, 45, 30).AddTicks(1234567), read.DateTime);
        Assert.Equal(new DateTimeOffset(1815, 12, 10, 13, 45, 30, TimeSpan.FromHours(2)), read.DateTimeOffset);
        Assert.Equal(-new TimeSpan(1, 2, 3, 4, 500), read.TimeSpan);
        Assert.Equal(new byte[] { 1, 2, 3, 255 }, read.Bytes);
        Assert.Equal(new Uri("https://example.org/a?b=c"), read.Uri);
        Assert.Equal(new Version(1, 2, 3, 4), read.Version);
#if NET
        Assert.Equal(new DateOnly(2026, 12, 17), read.DateOnly);
        Assert.Equal(new TimeOnly(13, 45, 30, 500), read.TimeOnly);
#endif
    }

    [Fact]
    public void EveryListedTypeIsReadAsTheSameValueJsonSerializerWouldRead()
    {
        Scalars read = Mapper<Scalars>.Map(Json.From(ScalarJson, Source))!;
        Scalars expected = JsonSerializer.Deserialize<Scalars>(ScalarJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(read));
    }

    [Fact]
    public void ADateWithoutAnOffsetKeepsItsKindAndOneWithZIsUtc()
    {
        Assert.Equal(DateTimeKind.Unspecified, Mapper<DateTime>.Map(Json.From("\"2026-01-02T03:04:05\"", Source)).Kind);
        Assert.Equal(DateTimeKind.Utc, Mapper<DateTime>.Map(Json.From("\"2026-01-02T03:04:05Z\"", Source)).Kind);
    }

    [Theory]
    [InlineData("00:00:00", 0)]
    [InlineData("1.00:00:00", 864000000000)]
    [InlineData("00:00:00.0000001", 1)]
    public void ATimeSpanIsReadInTheConstantFormat(string text, long ticks)
        => Assert.Equal(new TimeSpan(ticks), Mapper<TimeSpan>.Map(Json.From($"\"{text}\"", Source)));

#if NET
    [Theory]
    [InlineData("00:00:00", 0)]
    [InlineData("23:59:59", 863990000000)]
    [InlineData("12:30:00.0000001", 450000000001)]
    [InlineData("12:30:00.0000000", 450000000000)]
    public void ATimeOnlyIsReadWithOrWithoutAFraction(string text, long ticks)
        => Assert.Equal(new TimeOnly(ticks), Mapper<TimeOnly>.Map(Json.From($"\"{text}\"", Source)));
#endif

    [Fact]
    public void ANullableOfEveryTypeIsItsValueOrNull()
    {
        Nullables read = Mapper<Nullables>.Map(Json.From("""
            {"flag":false,"byte":2,"sByte":3,"short":4,"uShort":5,"int":6,"uInt":7,"long":8,"uLong":9,"float":2.5,"double":3.5,"decimal":4.5,
             "char":"y","guid":"6f9619ff-8b86-d011-b42d-00c04fc964ff","dateTime":"2026-01-02T00:00:00","dateTimeOffset":"2026-01-02T00:00:00+01:00",
             "timeSpan":"01:00:00","dateOnly":"2026-01-02","timeOnly":"01:02:03"}
            """, Source))!;

        Assert.Equal(false, read.Flag);
        Assert.Equal((byte)2, read.Byte);
        Assert.Equal((sbyte)3, read.SByte);
        Assert.Equal((short)4, read.Short);
        Assert.Equal((ushort)5, read.UShort);
        Assert.Equal(6, read.Int);
        Assert.Equal(7u, read.UInt);
        Assert.Equal(8L, read.Long);
        Assert.Equal(9ul, read.ULong);
        Assert.Equal(2.5f, read.Float);
        Assert.Equal(3.5, read.Double);
        Assert.Equal(4.5m, read.Decimal);
        Assert.Equal('y', read.Char);
        Assert.Equal(new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), read.Guid);
        Assert.Equal(new DateTime(2026, 1, 2), read.DateTime);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.FromHours(1)), read.DateTimeOffset);
        Assert.Equal(TimeSpan.FromHours(1), read.TimeSpan);
#if NET
        Assert.Equal(new DateOnly(2026, 1, 2), read.DateOnly);
        Assert.Equal(new TimeOnly(1, 2, 3), read.TimeOnly);
#endif
    }

    [Fact]
    public void ANullableThatIsJsonNullOrMissingStaysAsTheConstructorMadeIt()
    {
        Nullables nulls = Mapper<Nullables>.Map(Json.From("""{"flag":null,"int":null,"guid":null,"timeSpan":null}""", Source))!;
        Nullables none = Mapper<Nullables>.Map(Json.From("{}", Source))!;

        foreach (Nullables read in new[] { nulls, none })
        {
            Assert.Equal(true, read.Flag);
            Assert.Equal(1, read.Int);
            Assert.Equal(Guid.Empty, read.Guid);
            Assert.Equal(TimeSpan.Zero, read.TimeSpan);
        }
    }

    [Fact]
    public void ANullableFromAJsonNullThatTheConstructorLeftNullStaysNull()
    {
        Assert.Null(Mapper<NullableDefaults>.Map(Json.From("""{"number":null,"text":null}""", Source))!.Number);
        Assert.Null(Mapper<NullableDefaults>.Map(Json.From("{}", Source))!.Number);
        Assert.Equal(4, Mapper<NullableDefaults>.Map(Json.From("""{"number":4}""", Source))!.Number);
    }

    public sealed class NullableDefaults
    {
        public int? Number { get; set; }

        public string? Text { get; set; }
    }

    [Fact]
    public void AMissingPropertyAndAJsonNullLeaveTheMemberAsTheConstructorMadeIt()
    {
        foreach (string json in new[] { "{}", """{"name":null,"level":null,"active":null,"tags":null,"home":null}""" })
        {
            Defaults read = Mapper<Defaults>.Map(Json.From(json, Source))!;

            Assert.Equal("none", read.Name);
            Assert.Equal(5, read.Level);
            Assert.True(read.Active);
            Assert.Equal(["x"], read.Tags);
            Assert.Equal("start", read.Home!.City);
        }
    }

    [Fact]
    public void AnItemThatIsNotAnObjectIsRefused()
    {
        Assert.Throws<System.Data.DataException>(() => Mapper<Defaults>.Map(Json.From("[1,2]", Source)));
        Assert.Throws<System.Data.DataException>(() => Mapper<Defaults>.Map(Json.From("\"text\"", Source)));
        Assert.Throws<System.Data.DataException>(() => Mapper<Defaults>.Map(Json.From("5", Source)));
    }

    [Fact]
    public void ARecordIsBuiltThroughItsConstructor()
    {
        Assert.Equal(new Point(3, 4), Mapper<Point>.Map(Json.From("""{"x":3,"y":4}""", Source)));
        Assert.Equal(new Point(0, 4), Mapper<Point>.Map(Json.From("""{"y":4}""", Source)));
        Assert.Equal(new Shape("tri", 3, null), Mapper<Shape>.Map(Json.From("""{"name":"tri"}""", Source)));
        Assert.Equal(new Shape("sq", 4, new Inner { City = "x" }).Sides, Mapper<Shape>.Map(Json.From("""{"name":"sq","sides":4,"where":{"city":"x"}}""", Source))!.Sides);
        Assert.Equal("x", Mapper<Shape>.Map(Json.From("""{"name":"sq","sides":4,"where":{"city":"x"}}""", Source))!.Where!.City);
    }

    [Fact]
    public void AStructIsFilledMemberByMember()
    {
        Pair pair = Mapper<Pair>.Map(Json.From("""{"first":7,"second":"b"}""", Source));

        Assert.Equal(7, pair.First);
        Assert.Equal("b", pair.Second);
    }

    [Fact]
    public void PublicFieldsAndInitOnlyPropertiesAreSet()
    {
        Fields fields = Mapper<Fields>.Map(Json.From("""{"number":3,"label":"a"}""", Source))!;
        InitOnly init = Mapper<InitOnly>.Map(Json.From("""{"number":4,"label":"b"}""", Source))!;

        Assert.Equal(3, fields.Number);
        Assert.Equal("a", fields.Label);
        Assert.Equal(4, init.Number);
        Assert.Equal("b", init.Label);
    }

    [Fact]
    public void AMemberIsReadUnderItsOwnNameElseInCamelCase()
    {
        Assert.Equal("exact", Mapper<Aliased>.Map(Json.From("""{"Name":"exact"}""", Source))!.Name);
        Assert.Equal("camel", Mapper<Aliased>.Map(Json.From("""{"name":"camel"}""", Source))!.Name);
        Assert.Equal(5, Mapper<Aliased>.Map(Json.From("""{"Age":5}""", Source))!.Age);
        Assert.Equal(6, Mapper<Aliased>.Map(Json.From("""{"age":6}""", Source))!.Age);
    }

    [Fact]
    public void TheExactNameWinsOverTheNamingPolicy()
    {
        Assert.Equal("exact", Mapper<Aliased>.Map(Json.From("""{"name":"camel","Name":"exact"}""", Source))!.Name);
        Assert.Equal("exact", Mapper<Aliased>.Map(Json.From("""{"Name":"exact","name":"camel"}""", Source))!.Name);
    }

    [Fact]
    public void AnExactNameThatIsJsonNullFallsBackToTheNextName()
    {
        Assert.Equal("camel", Mapper<Aliased>.Map(Json.From("""{"Name":null,"name":"camel"}""", Source))!.Name);
    }

    [Fact]
    public void AnAliasIsReadWhenThePropertyOfTheMembersOwnNameIsNotThere()
    {
        Assert.Equal("a", Mapper<Aliased>.Map(Json.From("""{"full_name":"a"}""", Source))!.Name);
        Assert.Equal("b", Mapper<Aliased>.Map(Json.From("""{"alias":"b"}""", Source))!.Name);
        Assert.Equal("a", Mapper<Aliased>.Map(Json.From("""{"alias":"b","full_name":"a"}""", Source))!.Name);
        Assert.Equal("b", Mapper<Aliased>.Map(Json.From("""{"alias":"b","name":"c"}""", Source))!.Name);
        Assert.Equal("c", Mapper<Aliased>.Map(Json.From("""{"alias2":"b","name":"c"}""", Source))!.Name);
    }

    [Fact]
    public void ANamingPolicyOfOneIsTriedAfterTheExactName()
    {
        JsonSource snake = new(JsonNamingPolicy.SnakeCaseLower);

        Assert.Equal("a", Mapper<Names>.Map(Json.From("""{"first_name":"a"}""", snake))!.FirstName);
        Assert.Equal("b", Mapper<Names>.Map(Json.From("""{"FirstName":"b","first_name":"a"}""", snake))!.FirstName);
        Assert.Null(Mapper<Names>.Map(Json.From("""{"firstName":"a"}""", snake))!.FirstName);
    }

    [Fact]
    public void WithoutANamingPolicyOnlyTheMembersOwnNameIsRead()
    {
        JsonSource exact = new(null);

        Assert.Equal("a", Mapper<Names>.Map(Json.From("""{"FirstName":"a"}""", exact))!.FirstName);
        Assert.Null(Mapper<Names>.Map(Json.From("""{"firstName":"a"}""", exact))!.FirstName);
    }

    [Fact]
    public void NamesAreMatchedByCaseSoAnotherCaseIsAnotherProperty()
    {
        Assert.Null(Mapper<Names>.Map(Json.From("""{"FIRSTNAME":"a"}""", Source))!.FirstName);
        Assert.Null(Mapper<Names>.Map(Json.From("""{"firstname":"a"}""", Source))!.FirstName);
    }

    [Fact]
    public void AnEscapedPropertyNameIsMatchedAsItsText()
    {
        Assert.Equal("a", Mapper<Names>.Map(Json.From("""{"firstName":"a"}""", Source))!.FirstName);
    }

    [Fact]
    public void ThePropertyNamesOfTwoFindsOfOneMemberDescribeEqualValues()
    {
        // The engine finds a name more than once while a method is made; a source whose values were not equal would fail there.
        Assert.Equal("a", Mapper<Aliased>.Map(Json.From("""{"full_name":"a","age":3}""", Source))!.Name);
        Assert.Equal(3, Mapper<Aliased>.Map(Json.From("""{"full_name":"a","age":3}""", Source))!.Age);
    }

    [Fact]
    public void TheSourcesDescriptionAndPrefixedValuesAreAsDocumented()
    {
        Assert.Equal("the properties of the JSON object", Source.Description);
        Assert.False(Source.PrefixedValues);
        Assert.NotNull(JsonSource.Default);
        Assert.Same(JsonSource.Default, JsonSource.Default);
    }

    [Fact]
    public void TheMapMethodsTakeAnElement()
    {
        using JsonDocument document = JsonDocument.Parse("""{"x":1,"y":2}""");

        Assert.Equal(new Point(1, 2), Mapper<Point>.Map(Source.Item(document.RootElement)));
        Assert.Equal(new Point(1, 2), Source.For<Point>()(document.RootElement));
        Assert.Equal(new Point(1, 2), Mapper<Point>.MapAll(Source.Items([document.RootElement])).Single());
        Assert.Equal(new Point(1, 2), Mapper<Point>.Stream(Source.Items([document.RootElement])).Single());

        Pair2 filled = Mapper<Pair2>.Map(Source.Item(document.RootElement), new Pair2 { X = 7, Z = 9 });

        Assert.Equal((1, 2, 9), (filled.X, filled.Y, filled.Z));
    }

    public sealed class Pair2
    {
        public int X { get; set; }

        public int Y { get; set; }

        public int Z { get; set; }
    }

    [Fact]
    public void ANumberThatIsNotAnIntegerIsNotAnInt()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Point>.Map(Json.From("""{"x":1.5}""", Source)));

        Assert.StartsWith("Property 'x' could not be read into parameter 'X' of Point: ", failure.Message);
    }

    [Fact]
    public void ANumberWithAnotherCultureInMindIsReadInTheInvariantOne()
    {
        CultureInfo before = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("nb-NO");

            Assert.Equal(1.5, Mapper<Scalars>.Map(Json.From("""{"double":1.5}""", Source))!.Double);
            Assert.Equal(new TimeSpan(1, 2, 3, 4, 500), Mapper<Scalars>.Map(Json.From("""{"timeSpan":"1.02:03:04.5"}""", Source))!.TimeSpan);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void ANumberTypeThatIsNotListedIsReadFromAJsonNumberThroughAShapeConversion()
    {
        Holder read = Mapper<Holder>.Map(Json.From("""{"pointer":5,"unsignedPointer":6,"big":123456789012345678901234567890,"maybe":-7}""", Source))!;

        Assert.Equal((nint)5, read.Pointer);
        Assert.Equal((nuint)6, read.UnsignedPointer);
        Assert.Equal(System.Numerics.BigInteger.Parse("123456789012345678901234567890"), read.Big);
        Assert.Equal((nint)(-7), read.Maybe);
    }

    [Fact]
    public void ANumberTypeThatIsNotListedFailsForAJsonStringAndForOutOfRange()
    {
        DataException text = Assert.Throws<DataException>(() => Mapper<Holder>.Map(Json.From("""{"pointer":"5"}""", Source)));
        DataException big = Assert.Throws<DataException>(() => Mapper<Holder>.Map(Json.From("""{"big":"5"}""", Source)));
        DataException fraction = Assert.Throws<DataException>(() => Mapper<Holder>.Map(Json.From("""{"big":1.5}""", Source)));

        Assert.StartsWith("Property 'pointer' could not be read into Holder.Pointer (IntPtr): ", text.Message);
        Assert.EndsWith("The requested operation requires an element of type 'Number', but the target element has type 'String'.", big.Message);
        Assert.StartsWith("Property 'big' could not be read into Holder.Big (BigInteger): ", fraction.Message);
    }

#if NET
    [Fact]
    public void AHalfAndAWideIntegerAreReadFromAJsonNumberToo()
    {
        WideHolder read = Mapper<WideHolder>.Map(Json.From("""{"half":1.5,"wide":-170141183460469231731687303715884105728,"unsignedWide":340282366920938463463374607431768211455}""", Source))!;

        Assert.Equal((Half)1.5, read.Half);
        Assert.Equal(Int128.MinValue, read.Wide);
        Assert.Equal(UInt128.MaxValue, read.UnsignedWide);
        Assert.Throws<DataException>(() => Mapper<WideHolder>.Map(Json.From("""{"half":"1.5"}""", Source)));
        Assert.Throws<DataException>(() => Mapper<WideHolder>.Map(Json.From("""{"unsignedWide":-1}""", Source)));
    }

    public sealed class WideHolder
    {
        public Half Half { get; set; }

        public Int128 Wide { get; set; }

        public UInt128 UnsignedWide { get; set; }
    }
#endif

    public sealed class Holder
    {
        public nint Pointer { get; set; }

        public nuint UnsignedPointer { get; set; }

        public System.Numerics.BigInteger Big { get; set; }

        public nint? Maybe { get; set; }
    }
}
