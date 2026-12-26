using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Reflection;
#if !NET
using System.Reflection.Emit;
#endif
using System.Text;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>What the CSV outputs write, rule by rule, and what they refuse.</summary>
public sealed class CsvWritingTests
{
    public sealed class Item
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    public sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public sealed class Person
    {
        public int Id { get; set; }

        public Address? Address { get; set; }

        public List<Item> Lines { get; set; } = [];

        public byte[]? Photo { get; set; }

        public Dictionary<string, int>? Marks { get; set; }

        public decimal Total { get; set; }
    }

    public enum Color
    {
        Red = 1,
        Green = 2,
    }

    public sealed class One<T>
    {
        public T? V { get; set; }

        public int Z { get; set; }
    }

    private static string Text<T>(T value, CsvOptions? options = null)
    {
        string csv = Mapper.Write(new One<T> { V = value }, Csv.ToText(options ?? new CsvOptions { HasHeader = false }));
        Assert.EndsWith((options?.Delimiter ?? ',') + "0\r\n", csv);
        return csv.Substring(0, csv.Length - 4);
    }

    private static string Refusal(Action write) => Assert.Throws<InvalidOperationException>(write).Message;

    // ----- Quoting, null, line ends -----

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData(" spaces ", " spaces ")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("\"", "\"\"\"\"")]
    [InlineData("\"\"", "\"\"\"\"\"\"")]
    [InlineData("say \"hi\" now", "\"say \"\"hi\"\" now\"")]
    [InlineData("\"start", "\"\"\"start\"")]
    [InlineData("end\"", "\"end\"\"\"")]
    [InlineData("a\rb", "\"a\rb\"")]
    [InlineData("a\nb", "\"a\nb\"")]
    [InlineData("a;b", "a;b")]
    [InlineData("=1+1", "=1+1")]
    [InlineData("æøå \U0001F600", "æøå \U0001F600")]
    [InlineData("", "\"\"")]
    [InlineData(null, "")]
    public void ATextIsQuotedWhereItMustBe(string? value, string expected) => Assert.Equal(expected, Text(value));

    [Fact]
    public void TheDelimiterThatIsSetIsTheOneThatIsQuoted()
    {
        CsvOptions options = new() { HasHeader = false, Delimiter = ';' };
        Assert.Equal("a,b", Text("a,b", options));
        Assert.Equal("\"a;b\"", Text("a;b", options));
    }

    [Fact]
    public void ANumberOrADateThatHoldsTheDelimiterIsQuoted()
    {
        Assert.Equal("\"-5\"", Text(-5, new CsvOptions { HasHeader = false, Delimiter = '-' }));
        Assert.Equal("5", Text(5, new CsvOptions { HasHeader = false, Delimiter = '-' }));
        Assert.Equal("\"1.5\"", Text(1.5m, new CsvOptions { HasHeader = false, Delimiter = '.' }));
        Assert.Equal("\"true\"", Text(true, new CsvOptions { HasHeader = false, Delimiter = 'e' }));
        Assert.Equal("\"2026-01-02T03:04:05\"", Text(new DateTime(2026, 1, 2, 3, 4, 5), new CsvOptions { HasHeader = false, Delimiter = ':' }));
    }

    [Fact]
    public void EveryLineEndsWithCrLfTheHeaderAndTheLastIncluded()
        => Assert.Equal("Id,Name\r\n1,a\r\n2,\r\n", Mapper.WriteAll(new List<Item> { new() { Id = 1, Name = "a" }, new() { Id = 2 } }, Csv.ToText()));

    [Fact]
    public void AMarkAsTheVeryFirstCharacterIsReadBack()
    {
        One<string>[] items = [new() { V = "\uFEFFa" }, new() { V = "\uFEFFb" }];
        CsvOptions options = new() { HasHeader = false, Columns = ["V", "Z"] };
        string csv = Mapper.WriteAll(items, Csv.ToText(options));

        Assert.Equal("\"\uFEFFa\",0\r\n\uFEFFb,0\r\n", csv);
        List<One<string>> back = Mapper<One<string>>.MapAll(Csv.From(new MemoryStream(CsvWritingKit.Utf8.GetBytes(csv)), options));
        Assert.Equal(["\uFEFFa", "\uFEFFb"], back.Select(item => item.V));
    }

    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    [InlineData(100_000)]
    public void ALongTextIsWrittenWhole(int length)
    {
        string text = new string('€', length - 2) + "\"x";
        string csv = Mapper.WriteAll(new[] { new Item { Id = 1, Name = text }, new Item { Id = 2, Name = text } }, Csv.ToText());
        string field = "\"" + text.Replace("\"", "\"\"") + "\"";
        Assert.Equal($"Id,Name\r\n1,{field}\r\n2,{field}\r\n", csv);
    }

    // ----- Header -----

    [Fact]
    public void TheHeaderIsLeftOutWhereTheOptionsSaySo()
        => Assert.Equal("1,a\r\n", Mapper.Write(new Item { Id = 1, Name = "a" }, Csv.ToText(new CsvOptions { HasHeader = false })));

    [Fact]
    public void ColumnsReplaceTheNamesOfTheHeader()
    {
        CsvOptions options = new() { Columns = ["Number", "Full, name"] };
        Assert.Equal("Number,\"Full, name\"\r\n1,a\r\n", Mapper.Write(new Item { Id = 1, Name = "a" }, Csv.ToText(options)));
        Assert.Equal("Number,\"Full, name\"\r\n1,a\r\n", Mapper.Write(new Dictionary<string, object?> { ["x"] = 1, ["y"] = "a" }, Csv.ToText(options)));
    }

    [Fact]
    public void ColumnsThatDoNotMatchInNumberAreRefused()
    {
        CsvOptions options = new() { Columns = ["Number"] };
        const string expected = "CsvOptions.Columns has 1 names, and the rows have 2 columns (Id, Name). Give one name for each column.";

        Assert.Equal(expected, Refusal(() => Mapper.WriteAll(new List<Item>(), Csv.ToText(options))));
        Assert.Equal(expected, Refusal(() => Mapper.Write(new Dictionary<string, int> { ["Id"] = 1, ["Name"] = 2 }, Csv.ToText(options))));

        options.HasHeader = false;
        Assert.Equal(expected, Refusal(() => Mapper.Write(new Item(), Csv.ToText(options))));
    }

    [Fact]
    public void WhatHoldsNoRowsGivesTheHeaderAloneWhereItsNamesAreKnown()
    {
        const string header = "Id,Name\r\n";
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));

        Assert.Equal(header, Mapper.WriteAll(new List<Item>(), Csv.ToText()));
        Assert.Equal(header, Mapper.WriteAll(Enumerable.Empty<Item>(), Csv.ToText()));
        Assert.Equal(header, Mapper.WriteAll((object)new List<Item>(), Csv.ToText()));
        Assert.Equal(header, Mapper.WriteAll(table, Csv.ToText()));
        Assert.Equal(header, Mapper.WriteAll(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal(header, Mapper.WriteAll<IDataReader, string>(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal(header, Mapper.Write(new List<Item>(), Csv.ToText()));
    }

    [Fact]
    public async Task TheSameHoldsWhereItIsAwaited()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));

        Assert.Equal("Id,Name\r\n", await Mapper.WriteAllAsync(CsvWritingKit.Async(new List<Item>()), Csv.ToText()));
        Assert.Equal("Id,Name\r\n", await Mapper.WriteAllAsync(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal("Id,Name\r\n", await Mapper.WriteAllAsync(table, Csv.ToText()));
        Assert.Equal("", await Mapper.WriteAllAsync(CsvWritingKit.Async(new List<Dictionary<string, int>>()), Csv.ToText()));
    }

    [Fact]
    public void WhatHoldsNoRowsGivesNothingWhereItsNamesAreNotKnown()
    {
        CsvOptions marked = new() { Encoding = Encoding.UTF8 };

        Assert.Equal("", Mapper.WriteAll(new List<Dictionary<string, object?>>(), Csv.ToText()));
        Assert.Equal("", Mapper.WriteAll(new List<object>(), Csv.ToText()));
        Assert.Equal("", Mapper.WriteAll(new DataTable().Rows, Csv.ToText()));
        Assert.Equal("", Mapper.WriteAll(new List<Item>(), Csv.ToText(new CsvOptions { HasHeader = false })));
        Assert.Empty(Mapper.WriteAll(new List<Dictionary<string, object?>>(), Csv.ToUtf8(marked)));
    }

    [Fact]
    public async Task WhatHoldsNoRowsGivesTheHeaderThatTheOptionsName()
    {
        CsvOptions options = new() { Columns = ["Id", "Full, name"], Encoding = Encoding.UTF8 };
        const string header = "Id,\"Full, name\"\r\n";
        List<Dictionary<string, object?>> none = [];

        Assert.All(CsvWritingKit.EveryOutput(none, 0, options), output => Assert.Equal("\uFEFF" + header, Encoding.UTF8.GetString(output.Bytes)));
        Assert.Equal(header, Mapper.WriteAll(new List<object>(), Csv.ToText(options)));
        Assert.Equal(header, await Mapper.WriteAllAsync(CsvWritingKit.Async(none), Csv.ToText(options)));

        options.HasHeader = false;
        Assert.Equal("", Mapper.WriteAll(none, Csv.ToText(options)));
    }

    // ----- Values -----

    [Fact]
    public void NumbersAreWrittenInTheInvariantCultureSoThatTheyReadBackEqual()
    {
        CultureInfo before = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("nb-NO");
            Assert.Equal("-1234567", Text(-1234567));
            Assert.Equal("-128", Text(sbyte.MinValue));
            Assert.Equal("65535", Text(ushort.MaxValue));
            Assert.Equal("4294967295", Text(uint.MaxValue));
            Assert.Equal("-9223372036854775808", Text(long.MinValue));
            Assert.Equal("18446744073709551615", Text(ulong.MaxValue));
            Assert.Equal("1234.50", Text(1234.50m));
            Assert.Equal("0.0000000000000000000000000001", Text(0.0000000000000000000000000001m));
            Assert.Equal("79228162514264337593543950335", Text(decimal.MaxValue));
            Assert.Equal("0.1", Text(0.1));
            Assert.Equal("0.30000000000000004", Text(0.1 + 0.2));
            Assert.Equal("1.7976931348623157E+308", Text(double.MaxValue));
            Assert.Equal("3.4028235E+38", Text(float.MaxValue));
            Assert.Equal("0.1", Text(0.1f));
            Assert.Equal("NaN", Text(double.NaN));
            Assert.Equal("-Infinity", Text(double.NegativeInfinity));
            Assert.Equal("true", Text(true));
            Assert.Equal("false", Text(false));
            Assert.Equal("123456789012345678901234567890", Text(BigInteger.Parse("123456789012345678901234567890")));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void DatesAreIso8601WithTheFractionThatIsThere()
    {
        DateTime date = new(2026, 3, 1, 14, 30, 5);
        TimeSpan offset = TimeZoneInfo.Local.GetUtcOffset(DateTime.SpecifyKind(date, DateTimeKind.Local));
        string local = $"{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hh\\:mm}";

        Assert.Equal("2026-03-01T14:30:05", Text(date));
        Assert.Equal("2026-03-01T00:00:00", Text(date.Date));
        Assert.Equal("2026-03-01T14:30:05.1", Text(date.AddMilliseconds(100)));
        Assert.Equal("2026-03-01T14:30:05.0000001Z", Text(DateTime.SpecifyKind(date.AddTicks(1), DateTimeKind.Utc)));
        Assert.Equal("2026-03-01T14:30:05" + local, Text(DateTime.SpecifyKind(date, DateTimeKind.Local)));
        Assert.Equal("2026-03-01T14:30:05.12-03:30", Text(new DateTimeOffset(date.AddMilliseconds(120), new TimeSpan(-3, -30, 0))));
        Assert.Equal("2026-03-01T14:30:05+00:00", Text(new DateTimeOffset(date, TimeSpan.Zero)));
        Assert.Equal("0001-01-01T00:00:00", Text(DateTime.MinValue));
        Assert.Equal("9999-12-31T23:59:59.9999999", Text(DateTime.MaxValue));
        Assert.Equal("1.02:03:04.5000000", Text(new TimeSpan(1, 2, 3, 4, 500)));
#if NET
        Assert.Equal("2026-03-01", Text(new DateOnly(2026, 3, 1)));
        Assert.Equal("04:05:06.007", Text(new TimeOnly(4, 5, 6, 7)));
#endif
    }

    [Fact]
    public void OtherValuesAreTheirText()
    {
        Guid guid = Guid.NewGuid();
        Assert.Equal(guid.ToString(), Text(guid));
        Assert.Equal("\"\"\"\"", Text('"'));
        Assert.Equal("ø", Text('ø'));
        Assert.Equal("https://example.com/a?b=1", Text(new Uri("https://example.com/a?b=1")));
        Assert.Equal("1.2.3", Text(new Version(1, 2, 3)));
        Assert.Equal("127.0.0.1", Text(IPAddress.Loopback));
#if NET
        Assert.Equal("1.5", Text((Half)1.5));
        Assert.Equal("-170141183460469231731687303715884105728", Text(Int128.MinValue));
        Assert.Equal("-5", Text((nint)(-5)));
        Assert.Equal("\",\"", Text(new Rune(',')));
        Assert.Equal("\"1,2\"", Text(new Joined("1,2")));
        Assert.Equal("\"\"", Text(new Joined("")));
        Assert.Equal(new string('9', 100_000), Text(new Joined(new string('9', 100_000))));
#endif
        Assert.Equal(new string('9', 1000), Text(BigInteger.Parse(new string('9', 1000), CultureInfo.InvariantCulture)));

        // On each side of every power of two, of ten and of the size that a number of 128 bits holds.
        for (int bits = 0; bits < 300; bits++)
        {
            foreach (BigInteger edge in new[] { BigInteger.One << bits, BigInteger.Pow(10, bits) })
            {
                foreach (BigInteger value in new[] { edge - 1, edge, edge + 1, 1 - edge, -edge, -edge - 1 })
                {
                    Assert.Equal(value.ToString(CultureInfo.InvariantCulture), Text(value));
                }
            }
        }

        Assert.Equal("\"-1701411834604692317316873037158841057290\"",
            Text(BigInteger.Parse("-1701411834604692317316873037158841057290", CultureInfo.InvariantCulture), new CsvOptions { HasHeader = false, Delimiter = '-' }));
        Assert.Equal("5", Text((int?)5));
        Assert.Equal("", Text((int?)null));
        Assert.Equal("5", Text((object)5));
        Assert.Equal("", Text((object?)null));
    }

#if NET
    /// <summary>A type that formats itself as any text, of any length.</summary>
    public readonly struct Joined(string text) : IUtf8SpanFormattable, IFormattable, IParsable<Joined>
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
            => Encoding.UTF8.TryGetBytes(text, utf8Destination, out bytesWritten);

        public string ToString(string? format, IFormatProvider? formatProvider) => text;

        public static Joined Parse(string s, IFormatProvider? provider) => new(s);

        public static bool TryParse(string? s, IFormatProvider? provider, out Joined result)
        {
            result = new(s ?? "");
            return true;
        }
    }
#else
    [Fact]
    public void ADateOrATimeOfARuntimeThatHasThemIsIso8601()
    {
        Assert.Equal("2026-01-02", Text(new DateOnly(new DateTime(2026, 1, 2))));
        Assert.Equal("03:04:05.678", Text(new TimeOnly(new DateTime(2026, 1, 2, 3, 4, 5, 678))));
    }

    /// <summary>A type of the caller's own that has the name of the framework's, and does not take the format of a date.</summary>
    [Fact]
    public void ADateThatDoesNotTakeTheFormatIsWrittenInItsOwn()
    {
        TypeBuilder type = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("own-date"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("own-date")
            .DefineType("System.DateOnly", TypeAttributes.Public | TypeAttributes.Sealed, typeof(ValueType), [typeof(IFormattable)]);
        type.DefineField("Day", typeof(int), FieldAttributes.Public);
        ILGenerator code = type.DefineMethod(
            "ToString", MethodAttributes.Public | MethodAttributes.Virtual, typeof(string), [typeof(string), typeof(IFormatProvider)]).GetILGenerator();
        Label refused = code.DefineLabel();
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Brtrue, refused);
        code.Emit(OpCodes.Ldstr, "its own");
        code.Emit(OpCodes.Ret);
        code.MarkLabel(refused);
        code.Emit(OpCodes.Newobj, typeof(FormatException).GetConstructor(Type.EmptyTypes)!);
        code.Emit(OpCodes.Throw);

        Assert.Equal("its own", typeof(CsvWritingTests).GetMethod(nameof(Mapped), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(type.CreateTypeInfo()!.AsType()).Invoke(null, null));
    }

    private static string? Mapped<T>() where T : struct => Mapper<One<string>>.Map(new One<T>()).V;
#endif

    [Fact]
    public void ARuneIsItsTextInEveryBuild()
    {
        Assert.Equal("x", Text(new Rune('x')));
        Assert.Equal("\",\"", Text(new Rune(',')));
        Assert.Equal("x", Text((Rune?)new Rune('x')));
        Assert.Equal("", Text((Rune?)null));
        Assert.Equal("x", Text((object)new Rune('x')));
        Assert.Equal(
            "Row 1 is a single value (Rune), which has no column name. Give its one name in CsvOptions.Columns, or set HasHeader to false.",
            Refusal(() => Mapper.WriteAll(new[] { new Rune('x') }, Csv.ToText())));
    }

    public class Link(string text, UriKind kind = UriKind.Absolute) : Uri(text, kind);

    public class Host(byte[] address) : IPAddress(address);

    /// <summary>A class derived from one that is written as its text is written as that one is, wherever it is found.</summary>
    [Fact]
    public void AClassDerivedFromOneThatIsItsTextIsItsTextToo()
    {
        Assert.Equal("https://example.com/a", Text(new Link("https://example.com/a")));
        Assert.Equal("b/c", Text(new Link("b/c", UriKind.Relative)));
        Assert.Equal("\"b,c\"", Text(new Link("b,c", UriKind.Relative)));
        Assert.Equal("", Text((Link?)null));
        Assert.Equal("10.0.0.1", Text(new Host([10, 0, 0, 1])));

        foreach ((object value, string expected) in new (object, string)[]
        {
            (IPAddress.Loopback, "127.0.0.1"), (IPAddress.Parse("127.0.0.1"), "127.0.0.1"), (IPAddress.IPv6Loopback, "::1"),
            (new Host([10, 0, 0, 1]), "10.0.0.1"), (new Link("b/c", UriKind.Relative), "b/c"),
        })
        {
            Assert.Equal(expected, Text(value));

            DataTable table = new();
            table.Columns.Add("V", typeof(object));
            table.Rows.Add(value);
            Assert.Equal($"V\r\n{expected}\r\n", Mapper.WriteAll(table, Csv.ToText()));
            Assert.Equal($"V\r\n{expected}\r\n", Mapper.WriteAll(table.CreateDataReader(), Csv.ToText()));
            Assert.Equal($"V\r\n{expected}\r\n", Mapper.Write(new Dictionary<string, object> { ["V"] = value }, Csv.ToText()));
        }

        Assert.Equal("V\r\n127.0.0.1\r\n", Mapper.Write(new Dictionary<string, IPAddress> { ["V"] = IPAddress.Loopback }, Csv.ToText()));
        Assert.StartsWith("Row 1 is a single value (Link)", Refusal(() => Mapper.WriteAll(new[] { new Link("http://a") }, Csv.ToText())));
    }

#if NET
    /// <summary>A class that is text by its own say, as <see cref="Joined"/> is.</summary>
    public class Money : IFormattable, IParsable<Money>
    {
        public int Amount { get; set; }

        public string ToString(string? format, IFormatProvider? formatProvider) => Amount.ToString(formatProvider) + " kr";

        public static Money Parse(string s, IFormatProvider? provider) => new() { Amount = int.Parse(s.Split(' ')[0], provider) };

        public static bool TryParse(string? s, IFormatProvider? provider, out Money result)
        {
            result = Parse(s ?? "0", provider);
            return true;
        }
    }

    public sealed class Change : Money;

    [Fact]
    public void AClassDerivedFromOneThatFormatsItselfIsWrittenAsThatOne()
    {
        Assert.Equal("5 kr", Text(new Money { Amount = 5 }));
        Assert.Equal("5 kr", Text(new Change { Amount = 5 }));
        Assert.Equal("5 kr", Text((object)new Change { Amount = 5 }));
        Assert.StartsWith("Row 1 is a single value (Change)", Refusal(() => Mapper.WriteAll(new[] { new Change() }, Csv.ToText())));
    }
#endif

    public enum Numbered : ulong
    {
        First = 1,
    }

    [Fact]
    public void AnEnumOfMoreValuesThanAreKeptIsWrittenRight()
    {
        for (int round = 0; round < 2; round++)
        {
            One<Numbered>[] items = [.. Enumerable.Range(1, 3000).Select(i => new One<Numbered> { V = (Numbered)i })];
            Assert.Equal(
                "First,0\r\n" + string.Concat(Enumerable.Range(2, 2999).Select(i => $"{i},0\r\n")),
                Mapper.WriteAll(items, Csv.ToText(new CsvOptions { HasHeader = false })));
        }
    }

    [Fact]
    public void AnEnumIsItsName()
    {
        Assert.Equal("Green", Text(Color.Green));
        Assert.Equal("Red", Text((Color?)Color.Red));
        Assert.Equal("7", Text((Color)7));
        Assert.Equal("\"Read, Write\"", Text(Rights.Read | Rights.Write));
    }

    public enum Signed
    {
        One = 1,
    }

    /// <summary>The number of a value without a name is text of the invariant culture, whichever culture it is first asked for in.</summary>
    [Fact]
    public void AnEnumWithoutANameIsWrittenInTheInvariantCulture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        CultureInfo minus = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        minus.NumberFormat.NegativeSign = "\u2212";

        try
        {
            CultureInfo.CurrentCulture = minus;
            Assert.Equal("-6", Text((Signed)(-6)));
            Assert.Equal("-7", Mapper<One<string>>.Map(new One<Signed> { V = (Signed)(-7) }).V);
            Assert.Equal((Signed)(-7), Mapper<One<Signed>>.Map(new One<string> { V = "-7" }).V);
            Assert.Equal("One", Text(Signed.One));
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("-6", Text((Signed)(-6)));
            Assert.Equal("-7", Text((Signed)(-7)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Flags]
    public enum Rights
    {
        Read = 1,
        Write = 2,
    }

    // ----- Shapes -----

    [Fact]
    public void AnObjectInsideIsWrittenInItsPlaceAndACollectionIsLeftOut()
    {
        Person[] people =
        [
            new() { Id = 1, Address = new Address { City = "Bergen", Street = "Strandgaten 1" }, Lines = [new()], Photo = [1], Marks = new() { ["a"] = 1 }, Total = 2.5m },
            new() { Id = 2 },
        ];
        string csv = Mapper.WriteAll(people, Csv.ToText());
        Assert.Equal("Id,AddressCity,AddressStreet,Total\r\n1,Bergen,Strandgaten 1,2.5\r\n2,,,0\r\n", csv);

        List<Person> back = Mapper<Person>.MapAll(Csv.From(new MemoryStream(CsvWritingKit.Utf8.GetBytes(csv))));
        Assert.Equal("Strandgaten 1", back[0].Address!.Street);
        Assert.Null(back[1].Address);
    }

    public sealed class Blob(byte[] bytes)
    {
        public byte[] Bytes { get; } = bytes;
    }

    public sealed class Holder
    {
        public int Id { get; set; }

        public Blob? Blob { get; set; }
    }

    [Fact]
    public void ARegisteredConversionToTextIsUsed()
    {
        Mapper.AddConversion<Blob, string>(blob => Convert.ToBase64String(blob.Bytes));
        Mapper.AddConversion<string, Blob>(text => new Blob(Convert.FromBase64String(text)));

        string csv = Mapper.Write(new Holder { Id = 1, Blob = new Blob([1, 2, 3]) }, Csv.ToText());
        Assert.Equal("Id,Blob\r\n1,AQID\r\n", csv);
        Assert.Equal([1, 2, 3], Mapper<Holder>.MapAll(Csv.From(new MemoryStream(CsvWritingKit.Utf8.GetBytes(csv))))[0].Blob!.Bytes);
    }

    /// <summary>
    /// Bytes are left out, and are a column once there is a conversion of them to text. In a second copy of the
    /// library, as a conversion is registered for the whole process and other tests leave bytes out.
    /// </summary>
    [Fact]
    public void BytesAreLeftOutUnlessAConversionToTextIsRegistered()
    {
        System.Reflection.Assembly library = CsvWritingKit.AnotherLibrary();
        Assert.Equal("Id\r\n1\r\n", WriteWith(library, new Picture { Id = 1, Photo = [1, 2, 3] }));

        AddConversionTo<byte[], string>(library, Convert.ToBase64String);
        AddConversionTo<string, byte[]>(library, Convert.FromBase64String);

        // Another class: the methods for the first are made.
        string csv = WriteWith(library, new Scan { Id = 1, Photo = [1, 2, 3] });
        Assert.Equal("Id,Photo\r\n1,AQID\r\n", csv);
        Assert.Equal([1, 2, 3], ReadWith<Scan>(library, csv).Photo);
    }

    public sealed class Picture
    {
        public int Id { get; set; }

        public byte[]? Photo { get; set; }
    }

    public sealed class Scan
    {
        public int Id { get; set; }

        public byte[]? Photo { get; set; }
    }

    private static string WriteWith<T>(System.Reflection.Assembly library, T item)
    {
        object output = library.GetType("IsomerAce.Data.Csv", throwOnError: true)!.GetMethod("ToText")!.Invoke(null, [null])!;
        return (string)library.GetType("IsomerAce.Mapper", throwOnError: true)!.GetMethod("Write")!
            .MakeGenericMethod(typeof(T), typeof(string)).Invoke(null, [item, output])!;
    }

    private static T ReadWith<T>(System.Reflection.Assembly library, string csv)
    {
        object input = library.GetType("IsomerAce.Data.Csv", throwOnError: true)!.GetMethod("From")!
            .Invoke(null, [new MemoryStream(CsvWritingKit.Utf8.GetBytes(csv)), null, false])!;
        return (T)library.GetType("IsomerAce.Mapper`1", throwOnError: true)!.MakeGenericType(typeof(T)).GetMethods()
            .Single(method => method.Name == "Map" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1)
            .MakeGenericMethod(input.GetType()).Invoke(null, [input])!;
    }

    private static void AddConversionTo<TFrom, TTo>(System.Reflection.Assembly library, Func<TFrom, TTo> convert)
        => library.GetType("IsomerAce.Mapper", throwOnError: true)!.GetMethods()
            .Single(method => method.Name == "AddConversion" && method.GetGenericArguments().Length == 2)
            .MakeGenericMethod(typeof(TFrom), typeof(TTo)).Invoke(null, [convert]);

    [Fact]
    public void AViewIsItsRowsInItsOrder()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "a");
        table.Rows.Add(2, DBNull.Value);
        table.Rows.Add(3, "c");
        DataView view = new(table, "Id < 3", "Id desc", DataViewRowState.CurrentRows);
        const string expected = "Id,Name\r\n2,\r\n1,a\r\n";

        Assert.Equal(expected, Mapper.WriteAll(view, Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll((object)view, Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(view.Cast<DataRowView>(), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(view.Cast<object>(), Csv.ToText()));
        Assert.Equal("Id,Name\r\n1,a\r\n", Mapper.Write(view[1], Csv.ToText()));
        Assert.Equal("[{\"Id\":2,\"Name\":null},{\"Id\":1,\"Name\":\"a\"}]", Mapper.WriteAll(view, IsomerAce.Json.Json.ToText()));
        Assert.Equal("Id,Name\r\n", Mapper.WriteAll(new DataView(table, "Id > 5", "", DataViewRowState.CurrentRows), Csv.ToText()));

        Assert.Equal([2, 1], Mapper<Item>.MapAll(view).Select(item => item.Id));
        Assert.Equal(("a", 1), (Mapper<Item>.Map(view[1]).Name, Mapper<Item>.Map(view[1]).Id));
        Assert.Equal([2, 1], Mapper<Item>.MapAll(view.Cast<DataRowView>()).Select(item => item.Id));

        // The original of a row that is changed or deleted, which the view has and the row itself has not.
        table.AcceptChanges();
        table.Rows[0]["Name"] = "changed";
        table.Rows[2].Delete();
        DataView originals = new(table, "", "Id", DataViewRowState.OriginalRows);
        Assert.Equal("Id,Name\r\n1,a\r\n2,\r\n3,c\r\n", Mapper.WriteAll(originals, Csv.ToText()));
    }

    public sealed class TwoCities
    {
        public string? City { get; set; }

#pragma warning disable IDE1006
        public string? city { get; set; }
#pragma warning restore IDE1006
    }

    [Fact]
    public void NamesThatDifferInCaseAloneAreReadBackEachFromItsOwn()
    {
        TwoCities cased = new() { City = "a", city = "b" };
        string csv = Mapper.Write(cased, Csv.ToText());
        Assert.Equal("City,city\r\na,b\r\n", csv);

        using MemoryStream stream = new(CsvWritingKit.Utf8.GetBytes(csv));
        TwoCities read = Mapper<TwoCities>.Map(Csv.From(stream))!;
        Assert.Equal(("a", "b"), (read.City, read.city));

        TwoCities copy = Mapper<TwoCities>.Map(cased);
        Assert.Equal(("a", "b"), (copy.City, copy.city));
    }

#if NET
    /// <summary>A type that writes a byte that begins no character.</summary>
    public readonly struct Broken : IUtf8SpanFormattable, IFormattable, IParsable<Broken>
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider? provider)
        {
            bytesWritten = utf8Destination.Length > 0 ? 1 : 0;

            if (bytesWritten == 1)
            {
                utf8Destination[0] = 0xFF;
            }

            return bytesWritten == 1;
        }

        public string ToString(string? format, IFormatProvider? formatProvider) => "broken";

        public static Broken Parse(string s, IFormatProvider? provider) => default;

        public static bool TryParse(string? s, IFormatProvider? provider, out Broken result)
        {
            result = default;
            return true;
        }
    }

    [Fact]
    public void BytesThatAreNotUtf8AreRefused()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Text(new Broken()));
        Assert.Equal("Row 1 has a Broken in column 'V' that is written as bytes that are not UTF-8, which cannot be read back.", error.Message);
    }
#endif

    [Fact]
    public void EverySourceGivesTheSameRows()
    {
        const string expected = "Id,Name\r\n1,a\r\n2,\r\n";
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "a");
        table.Rows.Add(2, DBNull.Value);
        List<Item> items = [new() { Id = 1, Name = "a" }, new() { Id = 2 }];
        List<Dictionary<string, object?>> dictionaries = [new() { ["Id"] = 1, ["Name"] = "a" }, new() { ["Id"] = 2, ["Name"] = null }];

        Assert.Equal(expected, Mapper.WriteAll(items, Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(items.ToArray(), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(items.Where(_ => true), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(items.Cast<object>(), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(table, Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(table.Rows, Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(table.Rows.Cast<DataRow>(), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll<DbDataReader, string>(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal(expected, Mapper.WriteAll(dictionaries, Csv.ToText()));
        Assert.Equal("Id,Name\r\n1,a\r\n", Mapper.Write(items[0], Csv.ToText()));
        Assert.Equal("Id,Name\r\n1,a\r\n", Mapper.Write(table.Rows[0], Csv.ToText()));
        Assert.Equal("Id,Name\r\n1,a\r\n", Mapper.Write(dictionaries[0], Csv.ToText()));
    }

    [Fact]
    public async Task EverySourceGivesTheSameRowsWhereItIsAwaited()
    {
        const string expected = "Id,Name\r\n1,a\r\n2,\r\n";
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "a");
        table.Rows.Add(2, DBNull.Value);
        List<Item> items = [new() { Id = 1, Name = "a" }, new() { Id = 2 }];
        List<Dictionary<string, object?>> dictionaries = [new() { ["Id"] = 1, ["Name"] = "a" }, new() { ["Id"] = 2, ["Name"] = null }];

        Assert.Equal(expected, await Mapper.WriteAllAsync(items, Csv.ToText()));
        Assert.Equal(expected, await Mapper.WriteAllAsync(CsvWritingKit.Async(items), Csv.ToText()));
        Assert.Equal(expected, await Mapper.WriteAllAsync(CsvWritingKit.Async(dictionaries), Csv.ToText()));
        Assert.Equal(expected, await Mapper.WriteAllAsync(table, Csv.ToText()));
        Assert.Equal(expected, await Mapper.WriteAllAsync(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal(CsvWritingKit.Utf8.GetBytes(expected), await Mapper.WriteAllAsync(items, Csv.ToUtf8()));

        CsvWritingKit.BufferWriter buffer = new();
        Assert.Equal(2, await Mapper.WriteAllAsync(items, Csv.To(buffer)));
        Assert.Equal(CsvWritingKit.Utf8.GetBytes(expected), buffer.ToArray());
    }

    public class Animal
    {
        public string? Name { get; set; }

        public int Legs { get; set; }
    }

    public sealed class Bird : Animal
    {
        public int Wings { get; set; }
    }

    public readonly record struct Pair(int A, string B);

    [Fact]
    public void ItemsOfAnyKindAreRows()
    {
        Assert.Equal("A,B\r\n1,x\r\n", Mapper.WriteAll(new[] { new Pair(1, "x") }, Csv.ToText()));
        Assert.Equal("A,B\r\n", Mapper.WriteAll(Array.Empty<Pair>(), Csv.ToText()));
        Assert.Equal("Key,Value\r\na,1\r\n", Mapper.WriteAll(new List<KeyValuePair<string, int>> { new("a", 1) }, Csv.ToText()));

        IDictionary<string, object?> open = new System.Dynamic.ExpandoObject();
        open["A"] = 1;
        open["B"] = "x";
        Assert.Equal("A,B\r\n1,x\r\n", Mapper.WriteAll(new[] { open }, Csv.ToText()));

        // The class the list is declared with says the columns, for a derived item as for the others.
        Assert.Equal("Name,Legs\r\nWren,2\r\nCat,4\r\n", Mapper.WriteAll(new List<Animal> { new Bird { Name = "Wren", Legs = 2, Wings = 2 }, new() { Name = "Cat", Legs = 4 } }, Csv.ToText()));
    }

    /// <summary>A line of two fields apart by a space: the second may be missing.</summary>
    private sealed class LineSource : Source<string>
    {
        protected override IReadOnlyList<string> Names => ["First", "Second"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => names.Contains("First") ? Of(static line => line.Split(' ')[0], "the first field")
                : names.Contains("Second") ? Try(static (string line, out string value) => (value = line.Split(' ').ElementAtOrDefault(1)!) is not null, "the second field")
                : null;
    }

    [Fact]
    public async Task ItemsOfASourceOfYourOwnAreRows()
    {
        LineSource source = new();
        const string expected = "First,Second\r\na,b\r\nc,\r\n";

        Assert.Equal(expected, Mapper.WriteAll(source.Items(["a b", "c"]), Csv.ToText()));
        Assert.Equal(expected, await Mapper.WriteAllAsync(source.Items(["a b", "c"]), Csv.ToText()));
        Assert.Equal("First,Second\r\n", Mapper.WriteAll(source.Items([]), Csv.ToText()));
        Assert.Equal("First,Second\r\na,b\r\n", Mapper.Write(source.Item("a b"), Csv.ToText()));
    }

    [Fact]
    public void MoreKeysThanATargetKeepsAreWrittenAllTheSame()
    {
        Dictionary<string, int> wide = Enumerable.Range(0, 1500).ToDictionary(i => $"Key{i}", i => i);
        string[] lines = Mapper.WriteAll(new[] { wide, wide }, Csv.ToText()).Split(["\r\n"], StringSplitOptions.None);

        Assert.Equal(4, lines.Length);
        Assert.Equal(string.Join(",", wide.Keys), lines[0]);
        Assert.Equal(string.Join(",", wide.Values), lines[1]);
        Assert.Equal(lines[1], lines[2]);
    }

    // ----- Refusals -----

    [Fact]
    public void ANullItemIsRefused()
    {
        Assert.Equal("Row 2 is null. A null item cannot be written as CSV.", Refusal(() => Mapper.WriteAll(new[] { new Item(), null }, Csv.ToText())));
        Assert.Equal("Row 1 is null. A null item cannot be written as CSV.", Refusal(() => Mapper.Write<Item?, string>(null, Csv.ToText())));
        Assert.Equal("Row 1 is null. A null item cannot be written as CSV.", Refusal(() => Mapper.WriteAll(new object?[] { null }, Csv.ToText())));
    }

    public class Town
    {
        public string? City { get; set; }
    }

    public class Letter
    {
        public Town? Address { get; set; }
        public string? AddressCity { get; set; }
    }

    public struct Couple
    {
        public Town? A { get; set; }
        public Inner? AB { get; set; }
    }

    public class Inner
    {
        public string? City { get; set; }
    }

    public class Outer
    {
        public Middle? A { get; set; }
        public Town? AB { get; set; }
    }

    public class Middle
    {
        public Town? B { get; set; }
    }

    public class Cased
    {
        public Town? Address { get; set; }
        public string? Addresscity { get; set; }
    }

    [Fact]
    public void TwoMembersThatFlattenToOneNameAreRefused()
    {
        const string rest = "and one of them would be lost. Name the columns with CsvOptions.Columns, or rename one of the members.";
        string letter = $"Letter cannot be written by CsvTarget: Letter.AddressCity and Letter.Address.City are both written as 'AddressCity', {rest}";
        Letter item = new() { Address = new Town { City = "Oslo" }, AddressCity = "Bergen" };

        Assert.Equal(letter, Refusal(() => Mapper.Write(item, Csv.ToText())));
        Assert.Equal(letter, Refusal(() => Mapper.WriteAll(new[] { item }, Csv.ToText())));
        Assert.Equal(letter, Refusal(() => Mapper.WriteAll(new List<Letter>(), Csv.ToText())));
        Assert.Equal(letter, Refusal(() => Mapper.WriteAll(new object[] { item }, Csv.ToText())));
        Assert.Equal(
            $"Outer cannot be written by CsvTarget: Outer.A.B.City and Outer.AB.City are both written as 'ABCity', {rest}",
            Refusal(() => Mapper.WriteAll(new List<Outer>(), Csv.ToText())));

        // A reader finds a column in any case.
        Assert.Equal(
            $"Cased cannot be written by CsvTarget: Cased.Addresscity and Cased.Address.City are both written as 'AddressCity', {rest}",
            Refusal(() => Mapper.WriteAll(new List<Cased>(), Csv.ToText())));

        // Nothing is lost where the names differ, or where the caller gives them.
        Assert.Equal("ACity,ABCity\r\n", Mapper.WriteAll(new List<Couple>(), Csv.ToText()));
        Assert.Equal("One,Two\r\nOslo,Bergen\r\n", Mapper.Write(item, Csv.ToText(new CsvOptions { Columns = ["One", "Two"] })));
        Assert.Equal("One,Two\r\nOslo,Bergen\r\n", Mapper.WriteAll(new object[] { item }, Csv.ToText(new CsvOptions { Columns = ["One", "Two"] })));
    }

    [Fact]
    public void AColumnASourceHasTwiceIsWrittenAsItIs()
    {
        using CsvReader reader = Csv.From(new MemoryStream("A,A\n1,2\n"u8.ToArray())).Open();

        Assert.Equal("A,A\r\n1,2\r\n", Mapper.WriteAll(reader, Csv.ToText()));
    }

    [Fact]
    public void ASingleValueWithoutANameIsRefused()
    {
        const string reason = "which has no column name. Give its one name in CsvOptions.Columns, or set HasHeader to false.";
        Assert.Equal($"Row 1 is a single value (Int32), {reason}", Refusal(() => Mapper.WriteAll(new[] { 1, 2 }, Csv.ToText())));
        Assert.Equal($"Row 1 is a single value (String), {reason}", Refusal(() => Mapper.WriteAll(new List<string> { "a" }, Csv.ToText())));
        Assert.Equal($"Row 2 is a single value (Int32), {reason}", Refusal(() => Mapper.WriteAll(new object[] { new Item(), 5 }, Csv.ToText())));
        Assert.Equal($"Row 1 is a single value (Color), {reason}", Refusal(() => Mapper.Write(Color.Red, Csv.ToText())));
        Assert.Equal(
            "Row 1 is a Byte[], which has no text as CSV. Register a conversion of it to text with Mapper.AddConversion.",
            Refusal(() => Mapper.WriteAll(new List<byte[]> { new byte[] { 1 } }, Csv.ToText(new CsvOptions { Columns = ["V"] }))));

        const string names = "and CsvOptions.Columns has 2 names. Give one name for it.";
        CsvOptions two = new() { Columns = ["A", "B"] };
        Assert.Equal($"Row 1 is a single value (Int32), {names}", Refusal(() => Mapper.WriteAll(new[] { 1, 2 }, Csv.ToText(two))));
        two.HasHeader = false;
        Assert.Equal($"Row 1 is a single value (Int32), {names}", Refusal(() => Mapper.WriteAll(new[] { 1, 2 }, Csv.ToText(two))));
    }

    /// <summary>A sequence of single values is a file of one column, which the same options read back.</summary>
    [Fact]
    public async Task SingleValuesAreOneColumn()
    {
        await OneColumn([1, -2, int.MaxValue], "1\r\n-2\r\n2147483647\r\n");
        await OneColumn(new int?[] { 1, 2 }, "1\r\n2\r\n");
        await OneColumn(["a", "", "b,\"c\"", " d ", "1\r\n2"], "a\r\n\"\"\r\n\"b,\"\"c\"\"\"\r\n d \r\n\"1\r\n2\"\r\n");
        await OneColumn(['x', ',', ' '], "x\r\n\",\"\r\n \r\n");
        await OneColumn([true, false], "true\r\nfalse\r\n");
        await OneColumn([1.50m, -0.1m], "1.50\r\n-0.1\r\n");
        await OneColumn([0.1, double.MaxValue, double.NaN], "0.1\r\n1.7976931348623157E+308\r\nNaN\r\n");
        await OneColumn([ulong.MaxValue], "18446744073709551615\r\n");
        await OneColumn([new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff")], "6f9619ff-8b86-d011-b42d-00c04fc964ff\r\n");
        await OneColumn([new DateTime(2026, 3, 1, 14, 30, 0, DateTimeKind.Utc)], "2026-03-01T14:30:00Z\r\n");
        await OneColumn([new TimeSpan(1, 2, 3)], "01:02:03\r\n");
        await OneColumn([Color.Red, Color.Green], "Red\r\nGreen\r\n");
        await OneColumn([new Uri("https://example.com/a,b"), new Uri("c", UriKind.Relative)], "\"https://example.com/a,b\"\r\nc\r\n");
        await OneColumn([new Version(1, 2), new Version(1, 2, 3, 4)], "1.2\r\n1.2.3.4\r\n");
        await OneColumn([IPAddress.Parse("10.0.0.1"), IPAddress.IPv6Loopback], "10.0.0.1\r\n::1\r\n");
        await OneColumn([BigInteger.Pow(10, 40)], "1" + new string('0', 40) + "\r\n");
        await OneColumn([new Rune('a'), new Rune(',')], "a\r\n\",\"\r\n");
#if NET
        await OneColumn([new DateOnly(2026, 3, 1)], "2026-03-01\r\n");
        await OneColumn([new TimeOnly(14, 30)], "14:30:00\r\n");
        await OneColumn([Half.One], "1\r\n");
        await OneColumn([Int128.MinValue], "-170141183460469231731687303715884105728\r\n");
#endif
    }

    private static async Task OneColumn<T>(T[] items, string lines)
    {
        CsvOptions named = new() { Columns = ["V, 1"] };
        CsvOptions bare = new() { HasHeader = false };
        CsvOptions both = new() { HasHeader = false, Columns = ["V"] };

        foreach ((CsvOptions options, string expected) in new[] { (named, "\"V, 1\"\r\n" + lines), (bare, lines), (both, lines) })
        {
            Assert.Equal(expected, Mapper.WriteAll(items, Csv.ToText(options)));
            Assert.Equal(expected, Mapper.WriteAll(items.Select(item => (object)item!), Csv.ToText(options)));
            Assert.Equal(expected, await Mapper.WriteAllAsync(CsvWritingKit.Async(items), Csv.ToText(options)));
            Assert.Equal(items, Mapper<T>.MapAll(Csv.From(new MemoryStream(Encoding.UTF8.GetBytes(expected)), options)));
        }

        Assert.StartsWith("\"V, 1\"\r\n", Mapper.Write(items[0], Csv.ToText(named)));
        Assert.Equal("\"V, 1\"\r\n", Mapper.WriteAll(new T[0], Csv.ToText(named)));
        Assert.Equal("", Mapper.WriteAll(new T[0], Csv.ToText(bare)));
    }

    [Fact]
    public void ANullAmongSingleValuesIsRefused()
    {
        CsvOptions options = new() { Columns = ["V"] };
        const string expected = "Row 2 is null. A null item cannot be written as CSV.";
        Assert.Equal(expected, Refusal(() => Mapper.WriteAll(new int?[] { 1, null }, Csv.ToText(options))));
        Assert.Equal(expected, Refusal(() => Mapper.WriteAll(new[] { "a", null }, Csv.ToText(options))));
    }

    [Fact]
    public void ASingleValueOfATypeThatIsWrittenAsItsTextIsRefused()
    {
        Refused("Uri", new[] { new Uri("http://a") });
        Refused("Version", new[] { new Version(1, 2) });
        Refused("BigInteger", new[] { BigInteger.One });
        Refused("BigInteger", new BigInteger?[] { BigInteger.One });
        Refused("IPAddress", new[] { IPAddress.Loopback });
        Refused(IPAddress.Loopback.GetType().Name, new object[] { IPAddress.Loopback });
#if NET
        Refused("Half", new[] { Half.One });
        Refused("Int128", new[] { Int128.One });
        Refused("Rune", new[] { new Rune('a') });
#endif
        Assert.Equal("", Mapper.WriteAll(new List<Version>(), Csv.ToText()));

        static void Refused<T>(string type, T[] items) => Assert.Equal(
            $"Row 1 is a single value ({type}), which has no column name. Give its one name in CsvOptions.Columns, or set HasHeader to false.",
            Refusal(() => Mapper.WriteAll(items, Csv.ToText())));
    }

    [Fact]
    public void ARowWithOtherNamesThanTheHeaderIsRefused()
    {
        Dictionary<string, int> first = new() { ["A"] = 1, ["B"] = 2 };
        const string rule = "Every row must have the same columns, in any order.";

        Assert.Equal($"Row 2 has 'C', which is none of the columns: A, B. {rule}", Refusal(() => Mapper.WriteAll(new[] { first, new() { ["A"] = 1, ["C"] = 2 } }, Csv.ToText())));
        Assert.Equal($"Row 3 has no value for the column 'B'. {rule}", Refusal(() => Mapper.WriteAll(new[] { first, first, new() { ["A"] = 1 } }, Csv.ToText())));
        Assert.Equal($"Row 2 has 'C', which is none of the columns: A, B. {rule}", Refusal(() => Mapper.WriteAll(new[] { first, new() { ["A"] = 1, ["B"] = 2, ["C"] = 3 } }, Csv.ToText())));
        Assert.Equal($"Row 2 has 'b', which is none of the columns: A, B. {rule}", Refusal(() => Mapper.WriteAll(new[] { first, new() { ["A"] = 1, ["b"] = 2 } }, Csv.ToText())));
        Assert.Equal($"Row 2 has 'Id', which is none of the columns: A, B. {rule}", Refusal(() => Mapper.WriteAll(new object[] { first, new Item() }, Csv.ToText())));

        // In another order too.
        Assert.Equal($"Row 2 has no value for the column 'A'. {rule}", Refusal(() => Mapper.WriteAll(new[] { first, new() { ["B"] = 2 } }, Csv.ToText())));
        Assert.Equal(
            $"Row 2 has 'C', which is none of the columns: A, B. {rule}",
            Refusal(() => Mapper.WriteAll(new[] { first, new() { ["B"] = 2, ["A"] = 1, ["C"] = 3 } }, Csv.ToText())));
    }

    /// <summary>Each value is under its own name, whatever order the keys of a row have.</summary>
    [Fact]
    public async Task ARowWithTheNamesInAnotherOrderIsPutInThatOfTheHeader()
    {
        Dictionary<string, object?>[] rows =
        [
            new() { ["A"] = 1, ["B"] = "x", ["C"] = null, ["D"] = "4" },
            new() { ["D"] = "a, \"b\"", ["C"] = 3, ["B"] = null, ["A"] = 2 },
            new() { ["A"] = 3, ["C"] = "c", ["B"] = "b", ["D"] = "" },
            new() { ["A"] = 4, ["B"] = 5, ["C"] = 6, ["D"] = 7 },
            new() { ["B"] = "y", ["A"] = 5, ["D"] = null, ["C"] = new string('z', 5000) },
        ];
        string body = $"1,x,,4\r\n2,,3,\"a, \"\"b\"\"\"\r\n3,b,c,\"\"\r\n4,5,6,7\r\n5,y,{new string('z', 5000)},\r\n";

        Assert.Equal("A,B,C,D\r\n" + body, Mapper.WriteAll(rows, Csv.ToText()));
        Assert.Equal("W,X,Y,Z\r\n" + body, Mapper.WriteAll(rows, Csv.ToText(new CsvOptions { Columns = ["W", "X", "Y", "Z"] })));
        Assert.Equal(body, Mapper.WriteAll(rows, Csv.ToText(new CsvOptions { HasHeader = false })));
        Assert.Equal("A,B,C,D\r\n" + body, await Mapper.WriteAllAsync(CsvWritingKit.Async(rows), Csv.ToText()));

        // More rows than are held at once, and more columns than are looked through.
        Dictionary<string, int> wide = Enumerable.Range(0, 300).ToDictionary(i => $"Key{i}", i => i);
        Dictionary<string, int> back = wide.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value);
        string line = string.Join(",", wide.Values);
        MemoryStream stream = new();
        Assert.Equal(200, Mapper.WriteAll(Enumerable.Range(0, 200).Select(i => i % 2 == 0 ? wide : back), Csv.To(stream)));
        Assert.All(Encoding.UTF8.GetString(stream.ToArray()).TrimEnd().Split(["\r\n"], StringSplitOptions.None).Skip(1), written => Assert.Equal(line, written));
    }

    public class Turned
    {
        public string? Name { get; set; }

        public int Id { get; set; }
    }

    [Fact]
    public void ObjectsOfTwoClassesWithTheSameNamesAreRowsOfOneFile()
        => Assert.Equal("Id,Name\r\n1,a\r\n2,b\r\n", Mapper.WriteAll(new object[] { new Item { Id = 1, Name = "a" }, new Turned { Id = 2, Name = "b" } }, Csv.ToText()));

    /// <summary>A column that is there twice is filled from the left, in the order the values come.</summary>
    [Fact]
    public void ANameThatIsThereTwiceIsPlacedTwice()
    {
        Assert.Equal("A,A,B\r\n1,2,3\r\n4,5,6\r\n", Mapper.WriteAll(Records("A,A,B\n1,2,3\n", "B,A,A\n6,4,5\n"), Csv.ToText()));
        Assert.Equal(
            "Row 2 has 'A' more often than there are columns of that name. Every row must have the same columns, in any order.",
            Refusal(() => Mapper.WriteAll(Records("A,A,B\n1,2,3\n", "A,A,A\n7,8,9\n"), Csv.ToText())));

        static IEnumerable<IDataRecord> Records(params string[] files)
        {
            foreach (string file in files)
            {
                using CsvReader reader = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes(file))).Open();

                while (reader.Read())
                {
                    yield return reader;
                }
            }
        }
    }

    [Fact]
    public void AMemberDeclaredAsAnObjectThatHoldsACollectionIsRefusedAndShiftsNoColumn()
        => Assert.Equal(
            "Row 2 has no value for the column 'V'. Every row must have the same columns, in any order.",
            Refusal(() => Mapper.WriteAll(new One<object>[] { new() { V = 1 }, new() { V = new[] { 1, 2 } } }, Csv.ToText())));

    [Fact]
    public void ANullInAFileOfOneColumnIsRefused()
    {
        var items = new[] { new { Name = (string?)"a" }, new { Name = (string?)null } };
        Assert.Equal(
            "Row 2 is a null in the only column, 'Name': it would be an empty line, which is passed over when the file is read.",
            Refusal(() => Mapper.WriteAll(items, Csv.ToText())));
        Assert.Equal("Name\r\n\"\"\r\n", Mapper.Write(new { Name = "" }, Csv.ToText()));
    }

    [Fact]
    public void AnItemWithNothingToWriteIsRefused()
        => Assert.StartsWith("Row 1 holds nothing that can be written as CSV", Refusal(() => Mapper.Write(new Dictionary<string, int>(), Csv.ToText())));

    [Fact]
    public void ARefusalIsTheSameFromAReader()
    {
        DataTable table = new();
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(DBNull.Value);
        Assert.StartsWith("Row 1 is a null in the only column, 'Name'", Refusal(() => Mapper.WriteAll(table.CreateDataReader(), Csv.ToText())));

        DataTable mixed = new();
        mixed.Columns.Add("A", typeof(object));
        mixed.Columns.Add("B", typeof(int));
        mixed.Rows.Add(new List<int>(), 1);
        Assert.StartsWith("Row 1 has no value for the column 'A'.", Refusal(() => Mapper.WriteAll(mixed.CreateDataReader(), Csv.ToText())));
    }

    [Fact]
    public void AnInputIsRefusedAndAnItemIsNotMany()
    {
        Assert.Contains("not written", Refusal(() => Mapper.WriteAll(Csv.File("orders.csv"), Csv.ToText())));
        Assert.Contains("Use Write", Refusal(() => Mapper.WriteAll(new Item(), Csv.ToText())));
        Assert.Throws<ArgumentNullException>("items", () => Mapper.WriteAll((List<Item>)null!, Csv.ToText()));
    }

    // ----- Options -----

    [Theory]
    [InlineData('"')]
    [InlineData('\r')]
    [InlineData('\n')]
    [InlineData('\0')]
    [InlineData('ø')]
    public void ADelimiterIsCheckedAsTheReaderChecksIt(char delimiter)
    {
        CsvOptions options = new() { Delimiter = delimiter };
        string expected = Assert.Throws<ArgumentException>(() => Csv.From(new MemoryStream(), options).Open()).Message;

        Assert.Equal(expected, Assert.Throws<ArgumentException>(() => Csv.ToText(options)).Message);
        Assert.Equal(expected, Assert.Throws<ArgumentException>(() => Csv.ToUtf8(options)).Message);
        Assert.Equal(expected, Assert.Throws<ArgumentException>(() => Csv.To(new MemoryStream(), options)).Message);
        Assert.Equal(expected, Assert.Throws<ArgumentException>(() => Csv.To(new CsvWritingKit.BufferWriter(), options)).Message);
        Assert.Equal(expected, Assert.Throws<ArgumentException>(() => Csv.ToFile("never.csv", options)).Message);
    }

    [Fact]
    public void ArgumentsAreCheckedWhenTheOutputIsMade()
    {
        Assert.Throws<ArgumentNullException>("stream", () => Csv.To((Stream)null!));
        Assert.Throws<ArgumentNullException>("utf8", () => Csv.To((System.Buffers.IBufferWriter<byte>)null!));
        Assert.Throws<ArgumentNullException>("path", () => Csv.ToFile(null!));
        Assert.Throws<ArgumentException>("path", () => Csv.ToFile(""));
        Assert.Throws<ArgumentException>(() => Csv.ToText(new CsvOptions { Columns = [] }));
    }

    [Fact]
    public void AnEncodingOtherThanUtf8IsRefusedByTheOutputsThatAreUtf8()
    {
        CsvOptions options = new() { Encoding = Encoding.Unicode };
        const string expected = "CsvOptions.Encoding is utf-16, and this output is UTF-8.";

        Assert.StartsWith(expected, Assert.Throws<ArgumentException>("options", () => Csv.ToUtf8(options)).Message);
        Assert.StartsWith(expected, Assert.Throws<ArgumentException>("options", () => Csv.To(new CsvWritingKit.BufferWriter(), options)).Message);
        Assert.Equal("Id,Name\r\n1,a\r\n", Mapper.Write(new Item { Id = 1, Name = "a" }, Csv.ToText(options)));
    }

    [Fact]
    public void TheEncodingThatIsNamedIsUsedWithItsMark()
    {
        Item item = new() { Id = 1, Name = "ø" };
        const string text = "Id,Name\r\n1,ø\r\n";

        foreach (Encoding encoding in new[]
        {
            Encoding.UTF8, new UTF8Encoding(false), Encoding.Unicode, Encoding.BigEndianUnicode, new UnicodeEncoding(false, false),
            Encoding.UTF32, Encoding.GetEncoding("iso-8859-1"),
        })
        {
            using MemoryStream stream = new();
            Mapper.Write(item, Csv.To(stream, new CsvOptions { Encoding = encoding }));
            Assert.Equal([.. encoding.GetPreamble(), .. encoding.GetBytes(text)], stream.ToArray());
        }

        Assert.Equal(CsvWritingKit.Utf8.GetBytes(text), Mapper.Write(item, Csv.ToUtf8()));
        Assert.Equal(CsvWritingKit.Utf8.GetBytes("\uFEFF" + text), Mapper.Write(item, Csv.ToUtf8(new CsvOptions { Encoding = Encoding.UTF8 })));
        Assert.Equal(text, Mapper.Write(item, Csv.ToText(new CsvOptions { Encoding = Encoding.UTF8 })));
    }

    /// <summary>
    /// A character the encoding does not have is refused. The encoding's own stand-in for one can be a quote or the
    /// delimiter, which would end a field where it does not end.
    /// </summary>
    [Theory]
    [InlineData("He said \u201Chi\u201D, twice", "\u201C", "U+201C")]
    [InlineData("a\uFF0Cb", "\uFF0C", "U+FF0C")]
    [InlineData("\u02BA", "\u02BA", "U+02BA")]
    [InlineData("5\u20AC", "\u20AC", "U+20AC")]
    [InlineData("\U0001F600", "\U0001F600", "U+1F600")]
    public async Task ACharacterTheEncodingDoesNotHaveIsRefused(string value, string character, string code)
    {
        foreach (Encoding encoding in new[] { Encoding.GetEncoding("iso-8859-1"), Encoding.ASCII })
        {
            CsvOptions options = new() { Encoding = encoding };
            string expected = $"has '{character}' ({code}), which CsvOptions.Encoding, {encoding.WebName}, does not have. Write it as UTF-8, or without the character.";
            Item[] few = [new() { Id = 1, Name = "a\r\n\"b\"" }, new() { Id = 2, Name = "\n" + value }, new() { Id = 3, Name = "\r\n" }];

            Assert.Equal("Row 2 " + expected, Refusal(() => Mapper.WriteAll(few, Csv.To(new MemoryStream(), options))));
            Assert.Equal("Row 2 " + expected, (await Assert.ThrowsAsync<InvalidOperationException>(
                () => Mapper.WriteAllAsync(few, Csv.To(new MemoryStream(), options)))).Message);

            // In a stretch that is sent before the end, and from a reader.
            DataTable table = new();
            table.Columns.Add("Name", typeof(string));

            for (int i = 1; i <= 5000; i++)
            {
                table.Rows.Add(i == 4000 ? value : "a, \"b\"\r\n");
            }

            Assert.Equal("Row 4000 " + expected, Refusal(() => Mapper.WriteAll(table.CreateDataReader(), Csv.To(new MemoryStream(), options))));

            CsvOptions named = new() { Encoding = encoding, Columns = ["Id", value] };
            Assert.Equal("The header " + expected, Refusal(() => Mapper.WriteAll(few.Take(1), Csv.To(new MemoryStream(), named))));
            Assert.Equal("The header " + expected, Refusal(() => Mapper.WriteAll(few.Take(0), Csv.To(new MemoryStream(), named))));
        }
    }

    [Fact]
    public void ACodePageWritesWhatItHasAndRefusesTheRest()
    {
#if NET
        Encoding windows = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
#else
        Encoding windows = Encoding.GetEncoding(1252);
#endif
        CsvOptions options = new() { Encoding = windows, HasHeader = false, Columns = ["Id", "Name"], Delimiter = ';' };
        Item item = new() { Id = 1, Name = "\u201C5 \u20AC\u201D; \u00F8" };
        using MemoryStream stream = new();
        Mapper.Write(item, Csv.To(stream, options));
        Assert.Equal(item.Name, Mapper<Item>.MapAll(Csv.From(new MemoryStream(stream.ToArray()), options))[0].Name);

        foreach (string value in new[] { "\uFF1B", "\uFF02", "\u02BA", "\u037E", "\u4E2D" })
        {
            Assert.StartsWith($"Row 1 has '{value}'", Refusal(() => Mapper.Write(new Item { Name = "a" + value }, Csv.To(new MemoryStream(), options))));
        }
    }

    [Fact]
    public void TheMarkComesBeforeAHeaderThatTheFirstRowSays()
        => Assert.Equal(
            CsvWritingKit.Utf8.GetBytes("\uFEFFA\r\n1\r\n"),
            Mapper.Write(new Dictionary<string, int> { ["A"] = 1 }, Csv.ToUtf8(new CsvOptions { Encoding = Encoding.UTF8 })));

    [Fact]
    public void AnOutputKeepsTheOptionsItWasMadeWith()
    {
        string[] columns = ["A", "B"];
        CsvOptions options = new() { Delimiter = ';', Columns = columns };
        Output<string> output = Csv.ToText(options);
        options.Delimiter = '|';
        columns[0] = "X";
        Assert.Equal("A;B\r\n1;a\r\n", Mapper.Write(new Item { Id = 1, Name = "a" }, output));
    }

    [Fact]
    public void OneOutputServesManyThreadsAtOnce()
    {
        Output<string> output = Csv.ToText(new CsvOptions { Delimiter = ';' });

        Parallel.For(0, 200, i =>
        {
            Item[] items = [.. Enumerable.Range(i, 300).Select(n => new Item { Id = n, Name = $"name \"{n}\"" })];
            string expected = "Id;Name\r\n" + string.Concat(items.Select(item => $"{item.Id};\"name \"\"{item.Id}\"\"\"\r\n"));
            Assert.Equal(expected, Mapper.WriteAll(items, output));
        });
    }

    [Fact]
    public void AWriteInsideAWriteHasABufferOfItsOwn()
    {
        IEnumerable<Item> items = Enumerable.Range(1, 3).Select(i => new Item { Id = i, Name = Mapper.Write(new Item { Id = i }, Csv.ToText()) });
        Assert.Equal(
            "Id,Name\r\n1,\"Id,Name\r\n1,\r\n\"\r\n2,\"Id,Name\r\n2,\r\n\"\r\n3,\"Id,Name\r\n3,\r\n\"\r\n",
            Mapper.WriteAll(items, Csv.ToText()));
    }
}
