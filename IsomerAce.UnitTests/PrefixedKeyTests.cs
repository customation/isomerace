namespace IsomerAce.UnitTests;

/// <summary>One dictionary on its own builds the objects inside an object from keys with the member's name in front, as a row does.</summary>
public sealed class PrefixedKeyTests
{
    public struct Point
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    public class City
    {
        public string? Name { get; set; }

        public int? Zip { get; set; }
    }

    public class Address
    {
        public string? Street { get; set; }

        public City? City { get; set; }
    }

    public sealed record Money(decimal Amount, string Currency);

    public class Order
    {
        public int Id { get; set; }

        public Point P { get; set; }

        public Point? Q { get; set; }

        public Address? Address { get; set; }

        public Money? Price { get; set; }
    }

    [Fact]
    public void ObjectsAreBuiltFromKeysWithTheirNameInFront()
    {
        Order order = Mapper<Order>.Map(new Dictionary<string, object?>
        {
            ["Id"] = 1, ["PX"] = 2, ["PY"] = "3", ["QX"] = 4,
            ["Address_Street"] = "Main", ["AddressCityName"] = "Bergen", ["price_amount"] = 5m, ["price_currency"] = "NOK",
        });

        Assert.Equal((1, 2, 3), (order.Id, order.P.X, order.P.Y));
        Assert.Equal((4, 0), (order.Q!.Value.X, order.Q.Value.Y));
        Assert.Equal(("Main", "Bergen", (int?)null), (order.Address!.Street, order.Address.City!.Name, order.Address.City.Zip));
        Assert.Equal(new Money(5m, "NOK"), order.Price);
    }

    [Fact]
    public void EveryKindOfDictionaryIsReadSo()
    {
        Assert.Equal(2, Mapper<Order>.Map(new Dictionary<string, int> { ["PX"] = 2 }).P.X);
        Assert.Equal(2, Mapper<Order>.Map(new Dictionary<string, string> { ["PX"] = "2" }).P.X);
        Assert.Equal(2, Mapper<Order>.Map((object)new Dictionary<string, object?> { ["PX"] = 2 }).P.X);
        Assert.Equal(2, Mapper<Order>.Map((IDictionary<string, object?>)new SortedDictionary<string, object?> { ["PX"] = 2 }).P.X);
        Assert.Equal(2, Mapper<Order>.MapAll(new[] { new Dictionary<string, object?> { ["PX"] = 2 } })[0].P.X);
    }

    [Fact]
    public void WithoutAValueForItAnObjectIsLeftAlone()
    {
        Order order = Mapper<Order>.Map(new Dictionary<string, object?> { ["Id"] = 1, ["AddressStreet"] = null, ["QX"] = null, ["Other"] = 5 });

        Assert.Null(order.Address);
        Assert.Null(order.Q);
        Assert.Null(order.Price);
        Assert.Equal(0, order.P.X);

        // One key of two: the constructor is given the default for the other, as for a row.
        Assert.Equal(new Money(5m, null!), Mapper<Order>.Map(new Dictionary<string, object?> { ["PriceAmount"] = 5m }).Price);
    }

    [Fact]
    public void AKeyOfTheMembersOwnNameComesFirst()
    {
        Order order = Mapper<Order>.Map(new Dictionary<string, object?> { ["P"] = new Point { X = 9 }, ["PX"] = 2 });
        Assert.Equal(9, order.P.X);

        order = Mapper<Order>.Map(new Dictionary<string, object?> { ["P"] = new Dictionary<string, object?> { ["X"] = 9 }, ["PX"] = 2 });
        Assert.Equal(9, order.P.X);
    }

    public class Renamed
    {
        [System.ComponentModel.DataAnnotations.Schema.Column("kunde")]
        public City? Customer { get; set; }

        public City? Other { get; set; }
    }

    [Fact]
    public void AKeyOfTheNameTheMemberIsGivenIsItsOwnToo()
    {
        City own = new() { Name = "own" };

        Renamed made = Mapper<Renamed>.Map(new Dictionary<string, object?> { ["kunde"] = own, ["CustomerName"] = "built" });
        Assert.Equal("own", made.Customer!.Name);

        made = Mapper<Renamed>.Map(new Dictionary<string, object?> { ["kunde"] = own, ["CustomerName"] = "built", ["OtherName"] = "other" });
        Assert.Equal(("own", "other"), (made.Customer!.Name, made.Other!.Name));

        made = new Renamed();
        Mapper<Renamed>.Map(new Dictionary<string, object?> { ["kunde"] = own, ["CustomerName"] = "built", ["OtherName"] = "other" }, made);
        Assert.Equal(("own", "other"), (made.Customer!.Name, made.Other!.Name));

        Assert.Equal("built", Mapper<Renamed>.Map(new Dictionary<string, object?> { ["CustomerName"] = "built" }).Customer!.Name);
    }

    public class Points
    {
        public City? P { get; set; }

        public City? Q { get; set; }

        public int? PZip { get; set; }
    }

    public sealed record PointsRecord(City? P, City? Q);

    public struct PointsStruct
    {
        public City? P { get; set; }

        public City? Q { get; set; }
    }

    /// <summary>Takes keys that differ in some characters for the same.</summary>
    private sealed class Passing(string over) : IEqualityComparer<string>
    {
        private string Rest(string key) => new([.. key.Where(one => !over.Contains(one))]);

        public bool Equals(string? x, string? y) => Rest(x!) == Rest(y!);

        public int GetHashCode(string key) => StringComparer.Ordinal.GetHashCode(Rest(key));
    }

    [Theory]
    [InlineData("-", "P-")]
    [InlineData(" ", " P")]
    [InlineData("_", "_P")]
    [InlineData("\u200d", "P\u200d")]
    public void TheComparerSaysWhichKeyIsAMembersOwn(string over, string key)
    {
        City own = new() { Name = "own" };
        Dictionary<string, object?> values = new(new Passing(over)) { [key] = own, ["PName"] = "built" };
        Dictionary<string, object?> more = new(values, values.Comparer) { ["QName"] = "other" };

        foreach (Dictionary<string, object?> one in new[] { values, more, values })
        {
            string? other = one == more ? "other" : null;

            Points made = Mapper<Points>.Map(one);
            Assert.Equal((own, other), (made.P, made.Q?.Name));

            made = Mapper<Points>.Map((IDictionary<string, object?>)one);
            Assert.Equal((own, other), (made.P, made.Q?.Name));

            made = Mapper<Points>.Map((object)new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(one));
            Assert.Equal((own, other), (made.P, made.Q?.Name));

            made = Mapper<Points>.MapAll(new[] { one })[0];
            Assert.Equal((own, other), (made.P, made.Q?.Name));

            made = new Points();
            Mapper<Points>.Map(one, made);
            Assert.Equal((own, other), (made.P, made.Q?.Name));

            PointsRecord record = Mapper<PointsRecord>.Map(one);
            Assert.Equal((own, other), (record.P, record.Q?.Name));

            PointsStruct value = Mapper<PointsStruct>.Map(one);
            Assert.Equal((own, other), (value.P, value.Q?.Name));
        }
    }

    [Fact]
    public void TheSameKeysAreReadByTheComparerOfEachDictionary()
    {
        City own = new() { Name = "own" };
        Dictionary<string, object?> passing = new(new Passing("-")) { ["P-"] = own, ["PName"] = "built" };
        Dictionary<string, object?> exact = new() { ["P-"] = own, ["PName"] = "built" };

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal("own", Mapper<Points>.Map(passing).P!.Name);
            Assert.Equal("built", Mapper<Points>.Map(exact).P!.Name);
        }

        // Of a dictionary that tells the cases apart another case is another key.
        Assert.Equal("built", Mapper<Points>.Map(new Dictionary<string, object?> { ["p"] = own, ["PName"] = "built" }).P!.Name);
        Assert.Equal("own", Mapper<Points>.Map(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["p"] = own, ["PName"] = "built" }).P!.Name);
    }

    [Fact]
    public void AKeyTheComparerTakesForAnotherMemberIsNotAPartOfAnObject()
    {
        Dictionary<string, object?> values = new(new Passing("_")) { ["P_Zip"] = 5, ["Other"] = 1 };

        foreach (Points made in new[] { Mapper<Points>.Map(values), Mapper<Points>.Map((IReadOnlyDictionary<string, object?>)new System.Collections.ObjectModel.ReadOnlyDictionary<string, object?>(values)) })
        {
            Assert.Equal(5, made.PZip);
            Assert.Null(made.P);
        }
    }

    public class Hidden
    {
        private Hidden(City q) => Given = q;

        public City? Q { get; set; }

        public City? Given { get; }
    }

    [Theory]
    [InlineData("q")]
    [InlineData("q-")]
    public void AParameterOfAPrivateConstructorHasAKeyOfItsOwnToo(string key)
    {
        City own = new() { Name = "own" };
        Hidden made = Mapper<Hidden>.Map(new Dictionary<string, object?>(new Passing("-")) { [key] = own, ["QName"] = "built" });

        Assert.Same(own, made.Given);
    }

    public class Letters
    {
        public int Id { get; set; }

        public City? Cust { get; set; }

        public City? Pre_fix { get; set; }

        public City? \u00c6rlig { get; set; }
    }

    [Theory]
    [InlineData("CustName", true)]
    [InlineData("custname", true)]
    [InlineData("_Cust_Name", true)]
    [InlineData("C_u_s_tName", true)]
    [InlineData("PREFIXNAME", true)]
    [InlineData("pre_fix_name", true)]
    [InlineData("\u00c6rligName", true)]
    [InlineData("\u00e6rlig_name", true)]
    [InlineData("Cus", false)]
    [InlineData("CusName", false)]
    [InlineData("City", false)]
    [InlineData("Unknown", false)]
    [InlineData("_", false)]
    [InlineData("", false)]
    public void AKeyIsToldByItsFirstCharactersInAnyCaseAndWithUnderscores(string key, bool built)
    {
        // Between dictionaries of the other kind, so that neither is taken for the one before.
        foreach (string other in new[] { "Zero", key, "CustZip", key, key, "Zero", key })
        {
            Dictionary<string, object?> values = new() { ["Id"] = 1, [other] = 5 };
            Letters one = Mapper<Letters>.Map(values);
            Letters read = Mapper<Letters>.Map((IDictionary<string, object?>)new SortedDictionary<string, object?>(values));
            bool any = other == key ? built : other == "CustZip";

            Assert.Equal(any, (one.Cust ?? one.Pre_fix ?? one.\u00c6rlig) != null);
            Assert.Equal(any, (read.Cust ?? read.Pre_fix ?? read.\u00c6rlig) != null);
            Assert.Equal(1, one.Id);
        }
    }

    public sealed class Several
    {
        public Several(int id, City cust) => Built = (id, cust, null);

        public Several(int id, City cust, City extra) => Built = (id, cust, extra);

        public (int Id, City? Cust, City? Extra) Built { get; }
    }

    [Fact]
    public void AParameterIsBuiltBesideOneWithAKeyOfItsOwn()
    {
        City own = new() { Name = "own" };
        Several made = Mapper<Several>.Map(new Dictionary<string, object?> { ["id"] = 1, ["cust"] = own, ["extraName"] = "built" });

        Assert.Same(own, made.Built.Cust);
        Assert.Equal("built", made.Built.Extra!.Name);
    }

    [Fact]
    public void AnObjectThatIsFilledKeepsWhatTheKeysDoNotHave()
    {
        Order order = new() { P = new Point { X = 1, Y = 2 } };
        Mapper<Order>.Map(new Dictionary<string, object?> { ["PX"] = 7 }, order);

        Assert.Equal((7, 2), (order.P.X, order.P.Y));
    }

    [Fact]
    public void ADictionaryAndTheRowOfItGiveTheSame()
    {
        Dictionary<string, object?> values = new() { ["Id"] = 1, ["PX"] = 2, ["AddressCityZip"] = 5003, ["PriceCurrency"] = "NOK" };
        using System.Data.DataTable table = new();

        foreach (string name in values.Keys)
        {
            table.Columns.Add(name, values[name]!.GetType());
        }

        table.Rows.Add([.. values.Values]);
        Order row = Mapper<Order>.Map(table.Rows[0]);
        Order one = Mapper<Order>.Map(values);

        Assert.Equal((row.Id, row.P, row.Q, row.Price, row.Address!.City!.Zip), (one.Id, one.P, one.Q, one.Price, one.Address!.City!.Zip));
    }
}
