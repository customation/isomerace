using System.Data;
using System.Net;
using System.Numerics;
using System.Text;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

using Json = IsomerAce.Json.Json;

/// <summary>The types that are their text, where a source has no text for them: from the values of a constructor, and classes derived from them.</summary>
public sealed class TextTypeConstructorTests
{
    private static DataTable Table(params (string Name, object Value)[] columns)
    {
        DataTable table = new();

        foreach ((string name, object value) in columns)
        {
            table.Columns.Add(name, value.GetType());
        }

        table.Rows.Add([.. columns.Select(column => column.Value)]);
        return table;
    }

    public sealed class Parts
    {
        public int Major { get; set; } = 1;

        public int Minor { get; set; } = 2;
    }

    public sealed class Holder<T>
    {
        public T? V { get; set; }
    }

    [Fact]
    public void AVersionIsMadeOfItsNumbers()
    {
        Assert.Equal([new Version(1, 2)], Mapper<Version>.MapAll(Table(("major", 1), ("minor", 2))));
        Assert.Equal([new Version(1, 2)], Mapper<Version>.MapAll(Table(("Minor", 2), ("Major", 1))));
        Assert.Equal([new Version(1, 2, 3)], Mapper<Version>.MapAll(Table(("major", 1), ("minor", 2), ("build", 3))));
        Assert.Equal([new Version(1, 2, 3, 4)], Mapper<Version>.MapAll(Table(("major", 1L), ("minor", 2L), ("build", 3L), ("revision", 4L))));
        Assert.Equal(new Version(1, 2), Mapper<Version>.Map(Table(("major", 1), ("minor", 2)).Rows[0]));

        using MemoryStream csv = new(Encoding.UTF8.GetBytes("major,minor\n1,2\n"));
        Assert.Equal([new Version(1, 2)], Mapper<Version>.MapAll(Csv.From(csv)));

        Assert.Equal(new Version(1, 2), Mapper<Version>.Map(new Dictionary<string, object?> { ["Major"] = 1, ["Minor"] = 2 }));
        Assert.Equal(new Version(1, 2), Mapper<Version>.Map(new Parts()));

        // As a member it is one value, with a column of its own.
        Assert.Null(Mapper<Holder<Version>>.MapAll(Table(("VMajor", 1), ("VMinor", 2)))[0].V);
    }

    [Fact]
    public void TheOthersAreMadeOfWhatTheirConstructorsTake()
    {
        Assert.Equal([IPAddress.Loopback], Mapper<IPAddress>.MapAll(Table(("address", new byte[] { 127, 0, 0, 1 }))));
        Assert.Equal([IPAddress.Parse("fe80::1%3")],
            Mapper<IPAddress>.MapAll(Table(("address", IPAddress.Parse("fe80::1").GetAddressBytes()), ("scopeid", 3L))));
        Assert.Equal([new Rune(65)], Mapper<Rune>.MapAll(Table(("value", 65))));
        Assert.Equal([new Uri("a/b", UriKind.Relative)], Mapper<Uri>.MapAll(Table(("uriString", "a/b"))));

        // Text in the first column is the value, whatever the others are.
        Assert.Equal([new Version(3, 4)], Mapper<Version>.MapAll(Table(("Name", "3.4"), ("Major", 1))));
        Assert.Equal([new BigInteger(7)], Mapper<BigInteger>.MapAll(Table(("value", 7))));
    }

    // ---- classes derived from them ----

    public sealed class Link(string text) : Uri(text, UriKind.RelativeOrAbsolute);

    public sealed class LinkWithMore(string text, int more = 5) : Uri(text, UriKind.RelativeOrAbsolute)
    {
        public int More { get; } = more;
    }

    public sealed class Host(string scheme, string host) : Uri(scheme + "://" + host);

    [Fact]
    public void AClassDerivedFromOneIsReadThroughItsConstructorThatTakesTheText()
    {
        Holder<Link> holder = new() { V = new Link("../a b") };
        string json = Mapper.Write(holder, Json.ToText());

        Assert.Equal("""{"V":"../a b"}""", json);
        Assert.Equal("../a b", Mapper<Holder<Link>>.Map(Json.From(json))!.V!.OriginalString);
        Assert.Equal("a", Mapper<Link>.Map(Json.From("\"a\""))!.OriginalString);
        Assert.Equal("a", Mapper<List<Link>>.Map(Json.From("[\"a\"]"))![0].OriginalString);
        Assert.Equal(5, Mapper<Holder<LinkWithMore>>.Map(Json.From("""{"V":"a"}"""))!.V!.More);

        using MemoryStream csv = new(Mapper.WriteAll(new[] { holder }, Csv.ToUtf8()));
        Assert.Equal("../a b", Mapper<Holder<Link>>.MapAll(Csv.From(csv))[0].V!.OriginalString);
        Assert.Equal("a", Mapper<Holder<Link>>.Map(Table(("V", "a")).Rows[0]).V!.OriginalString);
        Assert.Equal("a", Mapper<Holder<Link>>.Map(new Dictionary<string, object?> { ["V"] = "a" }).V!.OriginalString);
        Assert.Equal("a", Mapper<Holder<Link>>.Map(new Holder<string> { V = "a" }).V!.OriginalString);
        Assert.Equal("a", Mapper<Link>.Map("a").OriginalString);
    }

    [Fact]
    public void AnObjectOfTheConstructorsValuesMakesOneToo()
    {
        Assert.Equal("a", Mapper<Holder<Link>>.Map(Json.From("""{"V":{"text":"a"}}"""))!.V!.OriginalString);
        Assert.Equal(new Uri("http://b"), Mapper<Holder<Host>>.Map(Json.From("""{"V":{"scheme":"http","host":"b"}}"""))!.V);
    }

    private const string Advice = "Host has no public constructor that takes its text: register a conversion with Mapper.AddConversion<string, Host>.";

    [Fact]
    public void WithoutSuchAConstructorTheErrorSaysToRegisterAConversion()
    {
        DataException json = Assert.Throws<DataException>(() => Mapper<Holder<Host>>.Map(Json.From("""{"V":"http://a"}""")));
        Assert.StartsWith("Property 'v' could not be read into Holder`1.V (Host): ", json.Message);
        Assert.EndsWith(Advice, json.Message);

        DataException row = Assert.Throws<DataException>(() => Mapper<Holder<Host>>.Map(Table(("V", "http://a")).Rows[0]));
        Assert.Equal("Column 'V' (String) could not be read into Holder`1.V (Host): " + Advice, row.Message);

        using MemoryStream csv = new(Encoding.UTF8.GetBytes("V\nhttp://a\n"));
        DataException field = Assert.Throws<DataException>(() => Mapper<Holder<Host>>.MapAll(Csv.From(csv)));
        Assert.Equal("Column 'V' (String) could not be read into Holder`1.V (Host): " + Advice, field.Message);

        Assert.EndsWith(Advice, Assert.Throws<InvalidCastException>(() => Mapper<Holder<Host>>.Map(new Dictionary<string, object?> { ["V"] = "http://a" })).Message);
        Assert.EndsWith(Advice, Assert.Throws<InvalidOperationException>(() => Mapper<Holder<Host>>.Map(new Holder<string> { V = "http://a" })).Message);
    }

    // ---- empty text ----

    private static Dictionary<string, Func<object?>> EmptyInto<T>() => new()
    {
        ["row"] = static () => Mapper<Holder<T>>.Map(Table(("V", "")).Rows[0]).V,
        ["table"] = static () => Mapper<T>.MapAll(Table(("V", "")))[0],
        ["reader"] = static () => Mapper<Holder<T>>.MapAll(Table(("V", "")).CreateDataReader())[0].V,
        ["object column"] = static () =>
        {
            DataTable table = new();
            table.Columns.Add("V", typeof(object));
            table.Rows.Add("");
            return Mapper<Holder<T>>.MapAll(table)[0].V;
        },
        ["empty field"] = static () => Mapper<Holder<T>>.MapAll(Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("V,W\n,1\n"))))[0].V,
        ["empty field, whole"] = static () => Mapper<T>.MapAll(Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("V,W\n,1\n"))))[0],
        ["quoted field"] = static () => Mapper<Holder<T>>.MapAll(Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("V,W\n\"\",1\n"))))[0].V,
        ["dictionary"] = static () => Mapper<Holder<T>>.Map(new Dictionary<string, object?> { ["V"] = "" }).V,
        ["dictionary of strings"] = static () => Mapper<Holder<T>>.Map(new Dictionary<string, string> { ["V"] = "" }).V,
        ["object"] = static () => Mapper<Holder<T>>.Map(new Holder<string> { V = "" }).V,
        ["object of object"] = static () => Mapper<Holder<T>>.Map(new Holder<object> { V = "" }).V,
        ["string"] = static () => Mapper<T>.Map(""),
        ["JSON"] = static () => Mapper<Holder<T>>.Map(Json.From("""{"V":""}"""))!.V,
        ["JSON, whole"] = static () => Mapper<T>.Map(Json.From("\"\"")),
    };

    /// <summary>An empty field is null and any other empty text is an error, in one of these as in a number or a Guid.</summary>
    [Fact]
    public void EmptyTextIsWhatItIsForANumberOrAGuid()
    {
        Dictionary<string, Func<object?>> number = EmptyInto<int?>();
        Dictionary<string, Func<object?>>[] others =
            [EmptyInto<Guid?>(), EmptyInto<Version?>(), EmptyInto<BigInteger?>(), EmptyInto<Rune?>(), EmptyInto<IPAddress?>()];

        foreach (string source in number.Keys)
        {
            bool isNull = source.StartsWith("empty field", StringComparison.Ordinal);
            Assert.Equal((source, isNull), (source, IsNull(number[source])));
            Assert.All(others, other => Assert.Equal((source, isNull), (source, IsNull(other[source]))));
        }

        static bool IsNull(Func<object?> read)
        {
            Exception? error = Record.Exception(() => Assert.Null(read()));
            Assert.IsNotType<Xunit.Sdk.NullException>(error);
            return error == null;
        }
    }

    /// <summary>The library's own words for a date or a time that is none, which every build of it uses.</summary>
    [Theory]
    [InlineData("nonsense")]
    [InlineData("")]
    [InlineData("2026-13-45")]
    public void ADateOrATimeThatIsNoneIsNamedByItsType(string text)
    {
        None<DateOnly>("DateOnly");
        None<TimeOnly>("TimeOnly");

        void None<T>(string type)
        {
            using MemoryStream csv = new(Encoding.UTF8.GetBytes("V,W\n\"" + text + "\",1\n"));
            Assert.Equal(
                $"Column 'V' ({type}) could not be read into Holder`1.V ({type}): Line 2, column 'V': '{text}' is not a valid {type}.",
                Assert.Throws<DataException>(() => Mapper<Holder<T>>.MapAll(Csv.From(csv))).Message);
            Assert.Equal(
                $"Property 'v' could not be read into Holder`1.V ({type}): String '{text}' was not recognized as a valid {type}.",
                Assert.Throws<DataException>(() => Mapper<Holder<T>>.Map(Json.From("{\"V\":\"" + text + "\"}"))).Message);
        }
    }

    /// <summary>The empty text is an address: the relative one that has nothing in it. Only an empty field is null.</summary>
    [Fact]
    public void EmptyTextIsAnAddress()
    {
        foreach (KeyValuePair<string, Func<object?>> read in EmptyInto<Uri?>())
        {
            object? address = read.Value();
            Assert.Equal((read.Key, read.Key.StartsWith("empty field", StringComparison.Ordinal) ? null : ""), (read.Key, ((Uri?)address)?.OriginalString));
        }
    }
}
