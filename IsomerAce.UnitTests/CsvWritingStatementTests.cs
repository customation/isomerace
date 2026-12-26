using System.Data;
using System.Globalization;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using IsomerAce;
using IsomerAce.Data;
using IsomerAce.UnitTests;

// Not in IsomerAce.UnitTests, as for the other documents: the lines are written as a caller outside the library writes them.
namespace CsvWritingDocumentation;

/// <summary>What docs/csv.md says of a file that is written: a test for each line of its lists, named by the words the line begins with.</summary>
public sealed class CsvWritingStatementTests : IDisposable
{
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class SaysAttribute(string words) : Attribute
    {
        public string Words { get; } = words;
    }

    public class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public class Customer
    {
        public int Id { get; set; }

        public Address? Address { get; set; }
    }

    public sealed class Member : Customer
    {
        public int Points { get; set; }
    }

    public sealed class Parcel
    {
        public Address? Address { get; set; }

        public string? AddressCity { get; set; }
    }

    public sealed class Cities
    {
        public string? City { get; set; }

        public string? city { get; set; }
    }

    public readonly record struct Point(int X, int Y);

    public sealed record Pair<T>(int Id, T Point);

    public sealed class Level1
    {
        public int A { get; set; }

        public Level2? B { get; set; }
    }

    public sealed class Level2
    {
        public int A { get; set; }

        public Level3? B { get; set; }
    }

    public sealed class Level3
    {
        public int A { get; set; }

        public Level4? B { get; set; }
    }

    public sealed class Level4
    {
        public int A { get; set; }

        public Level5? B { get; set; }
    }

    public sealed class Level5
    {
        public int A { get; set; }
    }

    public sealed class Basket
    {
        public int Id { get; set; }

        public List<int> Lines { get; set; } = [1, 2];

        public byte[] Photo { get; set; } = [1];
    }

    public sealed class Holder<T>
    {
        public T? V { get; set; }

        public int Z { get; set; }
    }

    /// <summary>A source of the caller's: a number is a row of one column.</summary>
    private sealed class Numbered : Source<int>
    {
        protected override IReadOnlyList<string> Names => ["Id"];

        protected override SourceValue<int>? Find(IReadOnlyList<string> names) => names.Contains("Id") ? Of(static item => item, "the number") : null;
    }

    public sealed class Link(string text) : Uri(text, UriKind.RelativeOrAbsolute);

    /// <summary>A type of the caller's that is its text: it formats itself and has a Parse, and it cannot write into a buffer.</summary>
    public readonly struct Money(decimal amount) : IFormattable
#if NET
        , IParsable<Money>
#endif
    {
        public decimal Amount { get; } = amount;

        public string ToString(string? format, IFormatProvider? provider) => Amount.ToString(provider) + " kr";

        public static Money Parse(string text, IFormatProvider? provider) => new(decimal.Parse(text.Split(' ')[0], provider));

        public static bool TryParse(string? text, IFormatProvider? provider, out Money money)
        {
            money = Parse(text!, provider);
            return true;
        }
    }

    private readonly string _path = CsvWritingKit.NewPath();

    public void Dispose() => File.Delete(_path);

    private static CsvInput From(string csv, CsvOptions? options = null) => Csv.From(new MemoryStream(Encoding.UTF8.GetBytes(csv)), options);

    private static string Refused(Action write) => Assert.Throws<InvalidOperationException>(write).Message;

    /// <summary>The field a value is written as, which is read back as an equal value.</summary>
    private static string Field<T>(T value)
    {
        CsvOptions options = new() { HasHeader = false, Columns = ["V", "Z"] };
        string csv = Mapper.Write(new Holder<T> { V = value }, Csv.ToText(options));
        Assert.Equal(value, Mapper<Holder<T>>.Map(From(csv, options)).V);
        return csv.Substring(0, csv.Length - ",0\r\n".Length);
    }

    /// <summary>The lines of the lists and the tests are the same, so none is said twice and none is without a test.</summary>
    [Fact]
    public void EveryLineHasATest()
    {
        string document = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Documents", "docs", "csv.md")).Replace("\r\n", "\n");
        int start = document.IndexOf("## Writing a CSV file\n", StringComparison.Ordinal);
        string section = document.Substring(start, document.IndexOf("\n## ", start + 1, StringComparison.Ordinal) - start);

        string[] lines = [.. Regex.Matches(section, @"^- (\*\*(?<words>[^*]+)\*\*)?", RegexOptions.Multiline).Cast<Match>()
            .Select(line => Regex.Replace(line.Groups["words"].Value, @"\s+", " ")).OrderBy(words => words, StringComparer.Ordinal)];
        string[] tests = [.. typeof(CsvWritingStatementTests).GetMethods().Select(method => method.GetCustomAttribute<SaysAttribute>()?.Words)
            .OfType<string>().OrderBy(words => words, StringComparer.Ordinal)];

        Assert.Equal(tests, lines);
    }

    // ----- The columns -----

    [Fact]
    [Says("The columns are the members of the object")]
    public void TheColumns()
    {
        DataTable table = new();
        table.Columns.Add("B", typeof(int));
        table.Columns.Add("A", typeof(int));
        table.Rows.Add(1, 2);
        Assert.Equal("Id,AddressCity,AddressStreet\r\n1,,\r\n", Mapper.Write(new Customer { Id = 1 }, Csv.ToText()));
        Assert.Equal("B,A\r\n1,2\r\n", Mapper.WriteAll(table, Csv.ToText()));
        Assert.Equal("B,A\r\n1,2\r\n", Mapper.WriteAll(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal("B,A\r\n1,2\r\n", Mapper.Write(new Dictionary<string, int> { ["B"] = 1, ["A"] = 2 }, Csv.ToText()));
    }

    [Fact]
    [Says("A value is under its own name.")]
    public void TheOrderOfARow()
        => Assert.Equal(
            "A,B\r\n1,2\r\n3,4\r\n",
            Mapper.WriteAll(new Dictionary<string, int>[] { new() { ["A"] = 1, ["B"] = 2 }, new() { ["B"] = 4, ["A"] = 3 } }, Csv.ToText()));

    [Fact]
    [Says("An object is written as the type it is declared as")]
    public void ADerivedClass()
    {
        Member member = new() { Id = 1, Points = 5 };
        Assert.Equal("Id,AddressCity,AddressStreet\r\n1,,\r\n", Mapper.WriteAll(new Customer[] { member }, Csv.ToText()));
        Assert.Contains("Points", Mapper.WriteAll(new object[] { member }, Csv.ToText()));
    }

    [Fact]
    [Says("An object inside an object is written in its place")]
    public void AnObjectInside()
    {
        string csv = Mapper.Write(new Customer { Id = 1, Address = new Address { City = "Oslo" } }, Csv.ToText());
        Assert.Equal("Id,AddressCity,AddressStreet\r\n1,Oslo,\r\n", csv);
        Assert.Equal("Oslo", Mapper<Customer>.Map(From(csv)).Address!.City);
        Assert.Null(Mapper<Customer>.Map(From(Mapper.Write(new Customer(), Csv.ToText()))).Address);
        Assert.Null(Mapper<Customer>.Map(From(Mapper.Write(new Customer { Address = new Address() }, Csv.ToText()))).Address);

        // A struct with a constructor.
        Pair<Point> pair = new(1, new Point(2, 3));
        csv = Mapper.Write(pair, Csv.ToText());
        Assert.Equal("Id,PointX,PointY\r\n1,2,3\r\n", csv);
        Assert.Equal(pair, Mapper<Pair<Point>>.Map(From(csv)));

        // The item, and three objects inside one another in it.
        Level1 deep = new() { A = 1, B = new Level2 { A = 2, B = new Level3 { A = 3, B = new Level4 { A = 4, B = new Level5 { A = 5 } } } } };
        csv = Mapper.Write(deep, Csv.ToText());
        Assert.Equal("A,BA,BBA,BBBA\r\n1,2,3,4\r\n", csv);
        Assert.Equal(4, Mapper<Level1>.Map(From(csv)).B!.B!.B!.A);
    }

    [Fact]
    [Says("Two members that flatten to one name are refused.")]
    public void TwoMembersOfOneName()
    {
        Parcel parcel = new() { Address = new Address { City = "Oslo" }, AddressCity = "Bergen" };
        string message = Refused(() => Mapper.Write(parcel, Csv.ToText()));
        Assert.Contains("Parcel.AddressCity and Parcel.Address.City are both written as 'AddressCity'", message);
        Assert.Equal("A,B,C\r\nOslo,,Bergen\r\n", Mapper.Write(parcel, Csv.ToText(new CsvOptions { Columns = ["A", "B", "C"] })));
    }

    [Fact]
    [Says("Two columns can have one name")]
    public void TwoColumnsOfOneName()
    {
        string csv = Mapper.Write(new Cities { City = "Oslo", city = "Bergen" }, Csv.ToText());
        Assert.Equal("City,city\r\nOslo,Bergen\r\n", csv);
        Cities read = Mapper<Cities>.Map(From(csv));
        Assert.Equal(("Oslo", "Bergen"), (read.City, read.city));

        using CsvReader reader = From("Id,Id\n1,2\n").Open();
        Assert.Equal("Id,Id\r\n1,2\r\n", Mapper.WriteAll(reader, Csv.ToText()));
    }

    [Fact]
    [Says("A collection inside an item is left out")]
    public void ACollectionInside()
    {
        Assert.Equal("Id\r\n1\r\n", Mapper.Write(new Basket { Id = 1 }, Csv.ToText()));

        // What is registered is for the process, so it is registered in a library of its own.
        Assembly library = CsvWritingKit.AnotherLibrary();
        Type mapper = library.GetType("IsomerAce.Mapper")!;
        mapper.GetMethods().Single(method => method.Name == nameof(Mapper.AddConversion) && method.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(Func<,>))
            .MakeGenericMethod(typeof(byte[]), typeof(string)).Invoke(null, [(Func<byte[], string>)Convert.ToBase64String]);
        Type options = library.GetType("IsomerAce.Data.CsvOptions")!;
        object output = library.GetType("IsomerAce.Data.Csv")!.GetMethod(nameof(Csv.ToText), [options])!.Invoke(null, [null])!;
        MethodInfo write = mapper.GetMethods().Single(method => method.Name == nameof(Mapper.Write) && method.GetGenericArguments().Length == 2);
        Assert.Equal("Id,Photo\r\n1,AQ==\r\n", write.MakeGenericMethod(typeof(Basket), typeof(string)).Invoke(null, [new Basket { Id = 1 }, output]));
    }

    [Fact]
    [Says("A single value is a row of one field")]
    public void ASingleValue()
    {
        CsvOptions named = new() { Columns = ["Id"] };
        CsvOptions bare = new() { HasHeader = false };
        Assert.Equal("Id\r\n1\r\n2\r\n", Mapper.WriteAll(new[] { 1, 2 }, Csv.ToText(named)));
        Assert.Equal("1\r\n2\r\n", Mapper.WriteAll(new[] { 1, 2 }, Csv.ToText(bare)));
        Assert.Equal([1, 2], Mapper<int>.MapAll(From("Id\r\n1\r\n2\r\n", named)));
        Assert.Equal([1, 2], Mapper<int>.MapAll(From("1\r\n2\r\n", bare)));
        Assert.Equal("b/c\r\n", Mapper.WriteAll(new[] { new Uri("b/c", UriKind.Relative) }, Csv.ToText(bare)));
        Assert.Equal("a\r\n", Mapper.WriteAll(new[] { "a" }, Csv.ToText(bare)));

        // The pointer-sized integers have a text too.
        Assert.Equal([(nint)5, -1], Mapper<nint>.MapAll(From(Mapper.WriteAll(new nint[] { 5, -1 }, Csv.ToText(bare)), bare)));
        Assert.Equal([(nuint)5], Mapper<nuint>.MapAll(From("5\r\n", bare)));
    }

    // ----- The header -----

    [Fact]
    [Says("The header is the first line")]
    public void TheHeader()
    {
        Address address = new() { City = "Oslo", Street = "Main" };
        Assert.Equal("City,Street\r\nOslo,Main\r\n", Mapper.Write(address, Csv.ToText()));
        Assert.Equal("Oslo,Main\r\n", Mapper.Write(address, Csv.ToText(new CsvOptions { HasHeader = false })));
        Assert.Equal("A,B\r\nOslo,Main\r\n", Mapper.Write(address, Csv.ToText(new CsvOptions { Columns = ["A", "B"] })));
        Assert.Contains("Give one name for each column.", Refused(() => Mapper.Write(address, Csv.ToText(new CsvOptions { Columns = ["A"] }))));
    }

    [Fact]
    [Says("A list without rows gives the header alone")]
    public void NoRows()
    {
        DataTable table = new();
        table.Columns.Add("City", typeof(string));
        List<Dictionary<string, int>> none = [];
        Assert.Equal("City,Street\r\n", Mapper.WriteAll(new List<Address>(), Csv.ToText()));
        Assert.Equal("City\r\n", Mapper.WriteAll(table, Csv.ToText()));
        Assert.Equal("City\r\n", Mapper.WriteAll(table.CreateDataReader(), Csv.ToText()));
        Assert.Equal("A,B\r\n", Mapper.WriteAll(none, Csv.ToText(new CsvOptions { Columns = ["A", "B"] })));
        Assert.Equal("", Mapper.WriteAll(none, Csv.ToText()));
    }

    [Fact]
    [Says("A file without a header is read back into objects with `Columns`")]
    public void NoHeader()
    {
        CsvOptions options = new() { HasHeader = false };
        string csv = Mapper.Write(new Address { City = "Oslo", Street = "Main" }, Csv.ToText(options));
        Assert.Null(Mapper<Address>.Map(From(csv, options)).City);
        options.Columns = ["City", "Street"];
        Assert.Equal("Main", Mapper<Address>.Map(From(csv, options)).Street);
    }

    // ----- The fields -----

    [Fact]
    [Says("Every line ends with CRLF")]
    public void TheLineEnds()
        => Assert.Equal("Id\r\n1\r\n2\r\n", Mapper.WriteAll(new[] { new { Id = 1 }, new { Id = 2 } }, Csv.ToText()));

    [Fact]
    [Says("Quotes are written only where they are needed")]
    public void Quotes()
    {
        Assert.Equal("a b;'", Field("a b;'"));
        Assert.Equal("\"a,b\"", Field("a,b"));
        Assert.Equal("\"a\nb\"", Field("a\nb"));
        Assert.Equal("\"a\rb\"", Field("a\rb"));
        Assert.Equal("\"a\"\"b\"", Field("a\"b"));
        Assert.Equal("\"a;b\"\r\n", Mapper.Write("a;b", Csv.ToText(new CsvOptions { Delimiter = ';', HasHeader = false })));
    }

    [Fact]
    [Says("Null is an empty field")]
    public void Nulls()
    {
        Assert.Equal("", Field((string?)null));
        Assert.Equal("", Field((int?)null));
        Assert.Equal("\"\"", Field(""));
    }

    [Fact]
    [Says("UTF-8 is written without a byte order mark.")]
    public void TheEncoding()
    {
        CsvOptions marked = new() { Encoding = Encoding.UTF8, HasHeader = false };
        CsvOptions wide = new() { Encoding = Encoding.Unicode, HasHeader = false };
        CsvOptions latin = new() { Encoding = Encoding.GetEncoding("iso-8859-1"), HasHeader = false };
        Assert.Equal("é\r\n"u8.ToArray(), Written(new CsvOptions { HasHeader = false }));
        Assert.Equal("\uFEFFé\r\n"u8.ToArray(), Written(marked));
        Assert.Equal([0xFF, 0xFE, 0xE9, 0, (byte)'\r', 0, (byte)'\n', 0], Written(wide));
        Assert.Equal([0xE9, (byte)'\r', (byte)'\n'], Written(latin));

        Assert.Equal("é\r\n", Mapper.Write("é", Csv.ToText(wide)));
        Assert.Throws<ArgumentException>(() => Csv.ToUtf8(wide));
        Assert.Throws<ArgumentException>(() => Csv.To(new CsvWritingKit.BufferWriter(), wide));

        static byte[] Written(CsvOptions options)
        {
            using MemoryStream stream = new();
            Mapper.Write("é", Csv.To(stream, options));
            return stream.ToArray();
        }
    }

    // ----- The values -----

    [Fact]
    [Says("Numbers have the digits it takes to read the same number back.")]
    public void Numbers()
    {
        CultureInfo before = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("nb-NO");
            Assert.Equal("0.30000000000000004", Field(0.1 + 0.2));
            Assert.Equal("0.33333334", Field(1f / 3));
            Assert.Equal("-12.50", Field(-12.50m));
            Assert.Equal("true", Field(true));
            Assert.Equal("false", Field(false));
            Assert.Equal("Friday", Field(DayOfWeek.Friday));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    [Says("Dates are ISO 8601")]
    public void Dates()
    {
        DateTime date = new(2026, 3, 1, 14, 30, 0);
        Assert.Equal("2026-03-01T14:30:00", Field(date));
        Assert.Equal("2026-03-01T14:30:00.5", Field(date.AddMilliseconds(500)));
        Assert.Equal("2026-03-01T14:30:00Z", Field(DateTime.SpecifyKind(date, DateTimeKind.Utc)));
        Assert.Equal("2026-03-01T14:30:00+05:30", Field(new DateTimeOffset(date, new TimeSpan(5, 30, 0))));
        DateTime local = DateTime.SpecifyKind(date, DateTimeKind.Local);
        Assert.Equal("2026-03-01T14:30:00" + local.ToString("zzz", CultureInfo.InvariantCulture), Field(local));
    }

    [Fact]
    [Says("A `Uri`, a `Version`, an `IPAddress`, a `Rune` and a `BigInteger` are their text")]
    public void TypesThatAreTheirText()
    {
        Assert.Equal("HTTP://Example.com", Field(new Uri("HTTP://Example.com")));
        Assert.Equal("1.2.3", Field(new Version(1, 2, 3)));
        Assert.Equal("10.0.0.1", Field(IPAddress.Parse("10.0.0.1")));
        Assert.Equal("x", Field(new Rune('x')));
        Assert.Equal("1000000000000000000000000000000", Field(BigInteger.Pow(10, 30)));
        Assert.Equal("b/c", Field(new Link("b/c")));
    }

    [Fact]
    [Says("A type of your own that formats itself is its text")]
    public void TypesOfTheCallers() => Assert.Equal("12.5 kr", Field(new Money(12.5m)));

    [Fact]
    [Says("A text that starts with `=` is written as it is.")]
    public void AFormula() => Assert.Equal("=1+1", Field("=1+1"));

    // ----- Refused -----

    [Fact]
    [Says("A null item.")]
    public void ANullItem() => Assert.StartsWith("Row 2 is null.", Refused(() => Mapper.WriteAll(new[] { new Address { City = "a" }, null }, Csv.ToText())));

    [Fact]
    [Says("A single value without a name")]
    public void ASingleValueWithoutAName()
    {
        Assert.StartsWith("Row 1 is a single value (Int32), which has no column name.", Refused(() => Mapper.WriteAll(new[] { 1 }, Csv.ToText())));
        Assert.StartsWith(
            "Row 1 is a single value (Int32), and CsvOptions.Columns has 2 names.",
            Refused(() => Mapper.WriteAll(new[] { 1 }, Csv.ToText(new CsvOptions { Columns = ["A", "B"] }))));
    }

    [Fact]
    [Says("An item that is itself a collection")]
    public void ACollectionOfCollections()
    {
        const string words = " is itself a collection, and a row holds none.";
        CsvOptions bare = new() { HasHeader = false };
        List<List<int>> numbers = [[1, 2], [3]];

        Assert.StartsWith("Row 1" + words, Refused(() => Mapper.WriteAll(numbers, Csv.ToText(bare))));
        Assert.StartsWith("Row 1" + words, Refused(() => Mapper.WriteAll(new[] { new[] { new Address() } }, Csv.ToText())));
        Assert.StartsWith("Row 2" + words, Refused(() => Mapper.WriteAll(new object[] { 1, new List<int> { 2 } }, Csv.ToText(bare))));
        Assert.StartsWith("Row 1" + words, Refused(() => Mapper.WriteAllAsync(numbers, Csv.ToText(bare)).GetAwaiter().GetResult()));
    }

    [Fact]
    [Says("A row that lacks a name of the header, or has one more.")]
    public void OtherNames()
    {
        Dictionary<string, int> first = new() { ["A"] = 1, ["B"] = 2 };
        Assert.StartsWith("Row 2 has no value for the column 'B'.", Refused(() => Mapper.WriteAll(new[] { first, new() { ["A"] = 1 } }, Csv.ToText())));
        Assert.StartsWith(
            "Row 2 has 'C', which is none of the columns",
            Refused(() => Mapper.WriteAll(new[] { first, new() { ["C"] = 3, ["B"] = 2, ["A"] = 1 } }, Csv.ToText())));

        foreach (object value in new object[] { new List<int>(), new Address() })
        {
            Assert.StartsWith("Row 1 has no value for the column 'V'.", Refused(() => Mapper.Write(new Holder<object> { V = value }, Csv.ToText())));
        }
    }

    [Fact]
    [Says("A null in a file of one column.")]
    public void ANullInOneColumn()
        => Assert.StartsWith("Row 1 is a null in the only column, 'Name'", Refused(() => Mapper.Write(new { Name = (string?)null }, Csv.ToText())));

    [Fact]
    [Says("A character that the encoding does not have")]
    public void ACharacterTheEncodingDoesNotHave()
    {
        CsvOptions options = new() { Encoding = Encoding.GetEncoding("iso-8859-1") };
        Assert.Contains("U+20AC", Refused(() => Mapper.Write(new { Price = "5 €" }, Csv.To(new MemoryStream(), options))));
    }

    [Fact]
    [Says("A text that is not valid UTF-16")]
    public void HalfOfAPair()
    {
        Assert.StartsWith(
            "Row 1 has a text in 'Name' that is not valid UTF-16: character 3 of it is U+D800",
            Refused(() => Mapper.Write(new { Name = "ab\uD800" }, Csv.ToText())));
        Assert.StartsWith(
            "The header has a name that is not valid UTF-16: character 1 of it is U+DC00",
            Refused(() => Mapper.Write(new Dictionary<string, int> { ["\uDC00"] = 1 }, Csv.ToText())));
    }

    [Fact]
    [Says("Bytes that are not UTF-8")]
    public void BytesThatAreNotUtf8()
    {
#if NET
        Assert.Contains("bytes that are not UTF-8", Refused(() => Mapper.Write(new Holder<CsvWritingTests.Broken>(), Csv.ToText())));
#endif
    }

    // ----- The stream and the file -----

    [Fact]
    [Says("`Csv.To(stream)` leaves the stream open.")]
    public void TheStream()
    {
        using CsvWritingKit.ForwardStream stream = new();
        Mapper.WriteAll(Enumerable.Range(0, 5000).Select(i => new { Id = i, Name = "a name of some length" }), Csv.To(stream));
        Assert.False(stream.Closed);
        Assert.InRange(stream.LargestWrite, 16 * 1024, 17 * 1024);
        Assert.True(stream.Writes > 5);
    }

    [Fact]
    [Says("`Mapper.WriteAllAsync` makes no synchronous write or flush")]
    public async Task TheAwaitedStream()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));

        for (int i = 0; i < 20_000; i++)
        {
            table.Rows.Add(i);
        }

        await Awaited(table.CreateDataReader());
        await Awaited(CsvWritingKit.Async(Enumerable.Range(0, 20_000).Select(i => new { Id = i })));
        await Awaited(table);
        await Awaited(table.Rows);
        await Awaited(new Numbered().Items(Enumerable.Range(0, 20_000)));

        static async Task Awaited<T>(T rows)
        {
            using CsvWritingKit.AwaitedStream stream = new();
            Assert.Equal(20_000, await Mapper.WriteAllAsync(rows, Csv.To(stream)));
            Assert.InRange(stream.LargestWrite, 1, 17 * 1024);
        }
    }

    [Fact]
    [Says("`Csv.ToFile(path)` replaces the file and closes it.")]
    public void TheFile()
    {
        File.WriteAllText(_path, "what was there, which is longer than what comes");
        Assert.Equal(1, Mapper.Write(new { Id = 1 }, Csv.ToFile(_path)));
        Assert.Equal("Id\r\n1\r\n", File.ReadAllText(_path));

        Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(new[] { null, new { Id = 1 } }, Csv.ToFile(_path)));
        Assert.Equal("Id\r\n1\r\n", File.ReadAllText(_path));

        Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(new[] { new { Id = 1 }, null }, Csv.ToFile(_path)));
        Assert.False(File.Exists(_path));
    }

    // ----- What the values cost -----

    /// <summary>The bytes that a value of a row allocates, beyond what the call does.</summary>
    private static double Cost<T>(Func<int, T> value)
    {
        const int count = 6000;
        return (Allocated(count) - Allocated(10)) / (double)count;

        long Allocated(int rows)
        {
            long smallest = long.MaxValue;

            for (int run = 0; run < 12; run++)
            {
                // Values of their own for each run: an IPAddress of .NET Framework keeps its text.
                Holder<T>[] items = [.. Enumerable.Range(1, rows).Select(i => new Holder<T> { V = value(i) })];
                long before = GC.GetAllocatedBytesForCurrentThread();
                Mapper.WriteAll(items, Csv.To(Stream.Null));
                smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            return smallest;
        }
    }

    /// <summary>Less than this a row is nothing for a row: the count of a thread is not exact to the byte.</summary>
    private const double Nothing = 0.5;

    [Fact]
    [Says("A type of your own that cannot format itself into a buffer of UTF-8")]
    public void TheCostOfATypeOfTheCallers()
    {
        Assert.True(Cost(i => new Money(i)) > 20);

        // The rule that this is an exception of.
        Assert.InRange(Cost(i => i), 0, Nothing);
        Assert.InRange(Cost(i => i * 100L), 0, Nothing);
        Assert.InRange(Cost(i => i / 100m), 0, Nothing);
        Assert.InRange(Cost(i => new DateTime(2026, 1, 1).AddSeconds(i)), 0, Nothing);
        Assert.InRange(Cost(i => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(1)).AddTicks(i)), 0, Nothing);
        Assert.InRange(Cost(i => $"Customer, \"{i}\""), 0, Nothing);
    }

    [Fact]
    [Says("On .NET 8 a `BigInteger` of more than 127 bits")]
    public void TheCostOfALargeNumber()
    {
        double cost = Cost(i => BigInteger.Pow(10, 50) + i);
#if NET10_0_OR_GREATER
        Assert.InRange(cost, 0, Nothing);
#else
        Assert.True(cost > 20);
#endif
    }

    [Fact]
    [Says("On .NET Framework a `BigInteger`, a `Version` and an `IPAddress`")]
    public void TheCostOfTypesThatAreTheirText()
    {
        double[] costs = [Cost(i => new BigInteger(i))];
        costs = [.. costs, Cost(i => new Version(1, i)), Cost(i => new IPAddress([10, 0, (byte)(i >> 8), (byte)i]))];
#if NET
        Assert.All(costs, cost => Assert.InRange(cost, 0, Nothing));
#else
        Assert.All(costs, cost => Assert.True(cost > 20));
#endif
    }

    [Fact]
    [Says("On .NET Framework some `double` values")]
    public void TheCostOfADouble()
    {
        Random random = new(12);
        double usual = Cost(_ => random.NextDouble() * 1000);
        double small = Cost(_ => random.NextDouble() * 1E-40);
#if NET
        Assert.InRange(usual, 0, Nothing);
        Assert.InRange(small, 0, Nothing);
#else
        // A string of 17 digits and a point is about 64 bytes.
        Assert.InRange(usual / 64, 1 / 120.0, 1 / 30.0);
        Assert.True(small / 64 > 0.5);
#endif
    }
}
