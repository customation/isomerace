using System.Collections;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Mail;

namespace IsomerAce.UnitTests;

/// <summary>An object put together from values with its member's name in front, where its constructor or a member takes one of them not.</summary>
public sealed class FlattenedRefusalTests
{
    public sealed class Buyer
    {
        public Buyer(string name, int age)
        {
            Name = string.IsNullOrEmpty(name) ? throw new ArgumentException("no name", nameof(name)) : name;
            Age = age < 0 ? throw new ArgumentException("no age", nameof(age)) : age;
        }

        public string Name { get; }

        public int Age { get; }
    }

    public readonly struct Seller
    {
        public Seller(string name) => Name = name ?? throw new ArgumentNullException(nameof(name));

        public string Name { get; }

        public int Zip { get; init; }
    }

    public class Order
    {
        public int Id { get; set; }

        public Buyer? Buyer { get; set; }

        public Seller Seller { get; set; }

        public Seller? Other { get; set; }

        public MailAddress? Mail { get; set; }
    }

    public class Flat
    {
        public int Id { get; set; }

        public string? BuyerName { get; set; }

        public int BuyerAge { get; set; }
    }

    public struct Tagged
    {
        public string? Tags { get; set; }

        public int Zip { get; set; }
    }

    public sealed record Label(string? Tags, int Zip);

    public class Holder<T>
    {
        public int Id { get; set; }

        public T? A { get; set; }
    }

    public class Lists
    {
        public int Id { get; set; }

        public List<string>? ATags { get; set; }

        public int AZip { get; set; }
    }

    private static DataRow Row(params (string Name, object? Value)[] values)
    {
        DataTable table = new();

        foreach ((string name, object? value) in values)
        {
            table.Columns.Add(name, value?.GetType() ?? typeof(string));
        }

        return table.Rows.Add([.. values.Select(value => value.Value ?? DBNull.Value)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AnObjectThatRefusesANullOrAnEmptyTextIsLeftAlone(string? name)
    {
        Dictionary<string, object?> values = new() { ["Id"] = 1, ["BuyerName"] = name, ["BuyerAge"] = 0 };

        Assert.Equal((1, null), Read(Mapper<Order>.Map(Row(("id", 1), ("buyer_name", name), ("buyer_age", 0)))));
        Assert.Equal((1, null), Read(Mapper<Order>.Map(values)));
        Assert.Equal((1, null), Read(Mapper<Order>.Map(new Flat { Id = 1, BuyerName = name })));
        Assert.Equal((1, null), Read(Mapper<Order>.Project(new[] { new Flat { Id = 1, BuyerName = name } }.AsQueryable()).Single()));
        Assert.Equal((1, null), Read(new[] { new Flat { Id = 1, BuyerName = name } }.AsQueryable().Select(Mapper<Flat, Order>.Projection).Single()));

        static (int, string?) Read(Order order) => (order.Id, order.Buyer?.Name);
    }

    [Fact]
    public void AnAddressOfMailFromAnEmptyTextIsLeftAlone()
        => Assert.Null(Mapper<Order>.Map(Row(("id", 1), ("mail_address", ""))).Mail);

    [Fact]
    public void AStructThatRefusesANullIsLeftAlone()
    {
        Order order = Mapper<Order>.Map(Row(("seller_name", null), ("seller_zip", 5), ("other_name", null), ("other_zip", 5)));

        Assert.Equal((null, 0, null), (order.Seller.Name, order.Seller.Zip, order.Other));
    }

    [Fact]
    public void AnObjectIsMadeOfWhatItsConstructorTakesAndItsErrorIsLetThrough()
    {
        Assert.Equal("Ada", Mapper<Order>.Map(new Flat { BuyerName = "Ada", BuyerAge = 3 }).Buyer!.Name);
        Assert.Throws<ArgumentException>(() => Mapper<Order>.Map(new Flat { BuyerName = "Ada", BuyerAge = -3 }));
        Assert.Throws<ArgumentException>(() => Mapper<Order>.Map(new Dictionary<string, object?> { ["BuyerName"] = "Ada", ["BuyerAge"] = -3 }));
        Assert.Throws<DataException>(() => Mapper<Order>.Map(Row(("buyer_name", "Ada"), ("buyer_age", -3))));
    }

    [Fact]
    public void AnObjectWithAValueThatHasNoConversionIsLeftAlone()
    {
        Lists source = new() { Id = 1, ATags = ["x"], AZip = 5 };

        Assert.Equal((1, default(Tagged)), Read(Mapper<Holder<Tagged>>.Map(source)));
        Assert.Equal((1, null), Read(Mapper<Holder<Label>>.Map(source)));
        Assert.Equal((1, null), Read(Mapper<Holder<Lists>>.Map(new Dictionary<string, object?> { ["Id"] = 1, ["AId"] = new object() })));
        Assert.Equal((1, null), Read(Mapper<Holder<StructOfLists?>>.Map(Row(("id", 1), ("a_zip", 3), ("a_tags", "x")))));

        static (int, T?) Read<T>(Holder<T> holder) => (holder.Id, holder.A);
    }

    public struct StructOfLists
    {
        public Version[]? Tags { get; set; }

        public int Zip { get; set; }
    }

    /// <summary>A class derived from Uri that can be made without a text: an object with a member of its own.</summary>
    public class Site : Uri
    {
        public Site()
            : base("http://dflt/")
        {
        }

        public Site(string uriString)
            : base(uriString)
        {
        }

        public string? Title { get; set; }
    }

    /// <summary>As <see cref="Site"/>, and with no constructor that takes a text.</summary>
    public class Fixed : Uri
    {
        public Fixed()
            : base("http://dflt/")
        {
        }

        public string? Title { get; set; }
    }

    [Fact]
    public void AClassDerivedFromUriThatHasMembersOfItsOwnKeepsThem()
    {
        Assert.Equal("T", Mapper<Holder<Fixed>>.Map(Row(("id", 1), ("a_title", "T"))).A!.Title);
        Assert.Equal("T", Mapper<Holder<Fixed>>.Map(new { ATitle = "T" }).A!.Title);
        Assert.Equal("T", Mapper<Fixed>.Map(Row(("title", "T"))).Title);

        Assert.Equal("T", Mapper<Site>.Map(IsomerAce.Json.Json.From("""{"Title":"T"}"""))!.Title);
        Assert.Equal("T", Mapper<Site>.Map(Row(("uri_string", "http://x/"), ("title", "T"))).Title);

        Site site = new();
        Mapper<Site>.Map(Row(("title", "T")), site);
        Assert.Equal("T", site.Title);
        Assert.Contains("\"Title\":\"T\"", Mapper.Write(site, IsomerAce.Json.Json.ToText()));
    }

    [Fact]
    public void ANumberIntoATypeThatIsItsTextSaysThatThereIsNoMapping()
    {
        string message = Assert.Throws<InvalidOperationException>(() => Mapper<Holder<Uri>>.Map(new Holder<int> { A = 5 })).Message;

        Assert.Contains("There is no mapping from Int32 to Uri.", message);
        Assert.DoesNotContain("constructor", message);
    }

    [Fact]
    public void AnAddressFromTheNameOfItsConstructorsNumberIsThatNumber()
        => Assert.Equal(new IPAddress(16777343), Mapper<IPAddress>.Map(Row(("newAddress", "16777343"))));

    /// <summary>A class that is its text, whose constructor takes more than a dictionary has.</summary>
    public sealed class Place(string host, string? path) : Uri("http://" + host)
    {
        public string? Path { get; } = path;
    }

    [Fact]
    public void ATypeThatIsItsTextIsMadeOfADictionaryAsOfARow()
    {
        Assert.Equal(new Version(1, 2), Mapper<Version>.Map(new Dictionary<string, object?> { ["major"] = 1, ["minor"] = 2 }));
        Assert.Equal(new Version(1, 2), Mapper<Version>.Map(new Dictionary<string, object?> { ["v"] = "1.2", ["major"] = 3 }));
        Assert.Equal(IPAddress.Parse("1.2.3.4"), Mapper<IPAddress>.Map(new Dictionary<string, object?> { ["a"] = "1.2.3.4" }));
        Assert.Throws<InvalidCastException>(() => Mapper<Version>.Map(new Dictionary<string, object?> { ["major"] = 3 }));
        Assert.Equal("h", Mapper<Place>.Map(new Dictionary<string, object?> { ["host"] = "h" }).Host);
    }

    [Fact]
    public void AKeyOfAConstructorsParameterIsFoundInTheMembersOwnSpelling()
    {
        Named named = Mapper<Named>.Map(new Dictionary<string, object?> { ["Id"] = 8, ["CustomerName"] = "Ada" });
        Assert.Equal((8, "Ada"), (named.Id, named.Customer!.Name));
    }

    public sealed class Customer
    {
        public string? Name { get; set; }
    }

    public sealed class Named(int id, Customer? customer)
    {
        public int Id { get; } = id;

        public Customer? Customer { get; } = customer;
    }

    /// <summary>A dictionary that only looks keys up.</summary>
    private sealed class LookupOnly : IDictionary<string, object?>
    {
        public object? this[string key]
        {
            get => TryGetValue(key, out object? value) ? value : throw new KeyNotFoundException(key);
            set => throw new NotSupportedException();
        }

        public ICollection<string> Keys => throw new NotSupportedException();

        public ICollection<object?> Values => throw new NotSupportedException();

        public int Count => throw new NotSupportedException();

        public bool IsReadOnly => true;

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out object? value)
        {
            value = key == "Id" ? 4 : null;
            return value != null;
        }

        public bool ContainsKey(string key) => key == "Id";

        public void Add(string key, object? value) => throw new NotSupportedException();

        public void Add(KeyValuePair<string, object?> item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public bool Contains(KeyValuePair<string, object?> item) => throw new NotSupportedException();

        public void CopyTo(KeyValuePair<string, object?>[] array, int arrayIndex) => throw new NotSupportedException();

        public bool Remove(string key) => throw new NotSupportedException();

        public bool Remove(KeyValuePair<string, object?> item) => throw new NotSupportedException();

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ADictionaryThatOnlyLooksKeysUpGivesWhatItHas()
        => Assert.Equal(4, Mapper<Order>.Map((IDictionary<string, object?>)new LookupOnly()).Id);

#if NET
    [Fact]
    public void AKeyThatNoMemberTakesCostsNoAllocation()
    {
        Dictionary<string, object?> values = new() { ["Id"] = 1, ["Something"] = 2 };
        long before = 0;

        for (int i = 0; i < 2000; i++)
        {
            before = i == 1000 ? GC.GetAllocatedBytesForCurrentThread() : before;
            Mapper<Holder<Customer>>.Map(values);
        }

        // The object itself is all there is.
        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / 1000, 1, 40);
    }
#endif

    /// <summary>A date and a time of day of a runtime that a build knows by name are made of their parts, and written as them where nothing takes the whole.</summary>
    [Fact]
    public void ADateIsMadeOfItsParts()
    {
        Assert.Equal((2020, 1, 2), Parts(Mapper<DateOnly>.Map(Row(("d", "2020-01-02")))));

        static (int, int, int) Parts(DateOnly date) => (date.Year, date.Month, date.Day);
#if !NET
        Assert.Equal((2020, 1, 2), Parts(Mapper<DateOnly>.Map(Row(("year", 2020), ("month", 1), ("day", 2)))));
        Assert.Equal(36_000_000_000, Mapper<TimeOnly>.Map(Row(("ticks", 36_000_000_000))).Ticks);
        Assert.Equal((2020, 1, 2), Parts(Mapper<DateOnly>.Map(new { Year = 2020, Month = 1, Day = 2 })));
        Assert.Equal((2020, 1, 2), Parts(Mapper<DateOnly>.Map(IsomerAce.Json.Json.From("""{"Year":2020,"month":1,"Day":2}"""))));
        Assert.Equal((2020, 1, 2), Parts(Mapper<DateOnly>.Map(IsomerAce.Json.Json.From("\"2020-01-02\""))));
        Assert.Equal(37_230_040_050, Mapper<TimeOnly>.Map(IsomerAce.Json.Json.From("""{"Hour":10,"Minute":20,"Second":30,"Ticks":37230040050}""")).Ticks);
        Assert.Equal(
            37_230_040_050,
            Mapper<TimeOnly>.Map(IsomerAce.Json.Json.From("""{"Hour":1,"Minute":2,"Second":3,"Millisecond":4,"Microsecond":5}""")).Ticks);
        Assert.Contains("has no Month", Assert.Throws<DataException>(() => Mapper<DateOnly>.Map(IsomerAce.Json.Json.From("""{"Year":2020}"""))).Message);

        System.Text.StringBuilder text = new();
        Mapper.Write(new { A = new DateOnly(2020, 1, 2) }, new NumbersOnly().To(text));
        Assert.Equal("AYear=2020;AMonth=1;ADay=2;", text.ToString());
#endif
    }

#if !NET
    private sealed class NumbersOnly : Target<System.Text.StringBuilder, string>
    {
        public NumbersOnly()
            : base(name => name)
            => Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
    }
#endif
}
