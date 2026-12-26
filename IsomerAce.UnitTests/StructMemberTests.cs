using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Net;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A member that is a struct, or an object only its constructor makes, put together from the values that carry
/// its name in front: from every source that has them, as a class with a parameterless constructor is.
/// </summary>
public sealed partial class StructMemberTests
{
    public struct Address
    {
        public string? City { get; set; }
        public string? Street;
    }

    public readonly record struct Point(int X, int Y);

    public readonly struct Money(decimal amount, string currency)
    {
        public decimal Amount { get; } = amount;
        public string Currency { get; } = currency;
        public string Text => $"{Amount} {Currency}";
    }

    public struct Box
    {
        public string? Name { get; set; }
        public Point Low { get; set; }
        public Point? High { get; set; }
    }

    public readonly struct Frame(Point low, Money price)
    {
        public Point Low { get; } = low;
        public Money Price { get; } = price;
    }

    public class Room
    {
        public int Number { get; set; }
        public Point Door { get; set; }
    }

    public struct Site
    {
        public Room? Room { get; set; }
        public int Floor { get; set; }
    }

    public record Person(string Name, int Age)
    {
        public string? Title { get; set; }
    }

    public struct Counted
    {
        public Counted()
        {
            Step = 7;
        }

        public int Step { get; set; }
        public int Value { get; set; }
    }

    public class Order
    {
        public int Id { get; set; }
        public Address Address { get; set; }
        public Address? Billing { get; set; }
        public Point Origin { get; set; }
        public Money Total { get; set; }
        public Money? Discount { get; set; }
        public Box Box { get; set; }
        public Frame Frame { get; set; }
        public Site Site { get; set; }
        public Person? Buyer { get; set; }
        public Counted Count { get; set; }
        public Point Field;
    }

    private static readonly (string Name, object? Value)[] Full =
    [
        ("Id", 1), ("AddressCity", "Oslo"), ("AddressStreet", "Main"), ("BillingCity", "Bergen"), ("BillingStreet", null),
        ("OriginX", 2), ("OriginY", 3), ("TotalAmount", 4.5m), ("TotalCurrency", "NOK"), ("TotalText", "ignored"),
        ("DiscountAmount", 0.5m), ("DiscountCurrency", "EUR"),
        ("BoxName", "crate"), ("BoxLowX", 5), ("BoxLowY", 6), ("BoxHighX", 7), ("BoxHighY", 8),
        ("FramePriceCurrency", "SEK"), ("FramePriceAmount", 9m), ("FrameLowY", 11), ("FrameLowX", 10),
        ("SiteRoomNumber", 12), ("SiteRoomDoorX", 13), ("SiteRoomDoorY", 14), ("SiteFloor", 15),
        ("BuyerTitle", "Dr"), ("BuyerAge", 40), ("BuyerName", "Ada"), ("CountValue", 16), ("FieldX", 17), ("FieldY", 18),
    ];

    private static readonly (string Name, object? Value)[] Empty = [.. Full.Select(value => (value.Name, value.Name == "Id" ? (object?)2 : null))];

    private static DataTable Table(params (string Name, object? Value)[][] rows)
    {
        DataTable table = new();

        foreach ((string name, _) in rows[0])
        {
            object? value = rows.SelectMany(row => row).First(value => value.Name == name && value.Value != null).Value;
            table.Columns.Add(name, value!.GetType());
        }

        foreach ((string Name, object? Value)[] row in rows)
        {
            table.Rows.Add([.. row.Select(value => value.Value ?? DBNull.Value)]);
        }

        return table;
    }

    private static DataTable Rows()
    {
        (string, object?)[] typed = [.. Full.Select(value => value.Name == "BillingStreet" ? (value.Name, "Side") : value)];
        DataTable table = Table(typed, Empty);
        table.Rows[0]["BillingStreet"] = DBNull.Value;
        return table;
    }

    /// <summary>A row of text, each field under its column's name; a field that is null is missing.</summary>
    private sealed class FieldsSource(string[] columns) : Source<string?[]>
    {
        protected override SourceValue<string?[]>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                if (Array.FindIndex(columns, column => string.Equals(column, name, StringComparison.OrdinalIgnoreCase)) is int index and >= 0)
                {
                    return Try<int, string>(Read, index, name);
                }
            }

            return null;
        }

        private static bool Read(string?[] row, int index, out string value) => (value = row[index]!) != null;
    }

    private static void CheckFull(Order order)
    {
        Assert.Equal(1, order.Id);
        Assert.Equal(("Oslo", "Main"), (order.Address.City, order.Address.Street));
        Assert.Equal(("Bergen", null), (order.Billing!.Value.City, order.Billing.Value.Street));
        Assert.Equal(new Point(2, 3), order.Origin);
        Assert.Equal((4.5m, "NOK"), (order.Total.Amount, order.Total.Currency));
        Assert.Equal((0.5m, "EUR"), (order.Discount!.Value.Amount, order.Discount.Value.Currency));
        Assert.Equal(("crate", new Point(5, 6), new Point(7, 8)), (order.Box.Name, order.Box.Low, order.Box.High));
        Assert.Equal((new Point(10, 11), 9m, "SEK"), (order.Frame.Low, order.Frame.Price.Amount, order.Frame.Price.Currency));
        Assert.Equal((12, new Point(13, 14), 15), (order.Site.Room!.Number, order.Site.Room.Door, order.Site.Floor));
        Assert.Equal(new Person("Ada", 40) { Title = "Dr" }, order.Buyer);
        Assert.Equal((7, 16), (order.Count.Step, order.Count.Value));
        Assert.Equal(new Point(17, 18), order.Field);
    }

    private static void CheckEmpty(Order order)
    {
        Assert.Equal(2, order.Id);
        Assert.Null(order.Address.City);
        Assert.Null(order.Billing);
        Assert.Equal(default, order.Origin);
        Assert.Null(order.Total.Currency);
        Assert.Null(order.Discount);
        Assert.Null(order.Box.High);
        Assert.Null(order.Site.Room);
        Assert.Null(order.Buyer);
        Assert.Equal(0, order.Count.Step);
    }

    private static void Check(IReadOnlyList<Order> orders)
    {
        Assert.Equal(2, orders.Count);
        CheckFull(orders[0]);
        CheckEmpty(orders[1]);
    }

    [Fact]
    public void AReaderPutsThemTogether()
    {
        using DataTable table = Rows();
        using IDataReader reader = table.CreateDataReader();
        Check([.. Mapper<Order>.MapAll(reader)]);
    }

    [Fact]
    public void ATableAndARowPutThemTogether()
    {
        using DataTable table = Rows();
        Check([.. Mapper<Order>.MapAll(table)]);
        CheckFull(Mapper<Order>.Map(table.Rows[0]));
        CheckEmpty(Mapper<Order>.Map(table.Rows[1]));
    }

    [Fact]
    public void ACsvFilePutsThemTogether()
    {
        using DataTable table = Rows();
        string text = Mapper.WriteAll(table, Csv.ToText());
        using MemoryStream stream = new(System.Text.Encoding.UTF8.GetBytes(text));
        Check([.. Mapper<Order>.MapAll(Csv.From(stream))]);
    }

    [Fact]
    public void ASourceOfTheCallersOwnPutsThemTogether()
    {
        FieldsSource source = new([.. Full.Select(value => value.Name)]);
        string?[] full = [.. Full.Select(value => value.Value == null ? null : System.Convert.ToString(value.Value, System.Globalization.CultureInfo.InvariantCulture))];
        string?[] empty = [.. Empty.Select(value => value.Value == null ? null : "2")];

        Check([.. Mapper<Order>.MapAll(source.Items([full, empty]))]);
    }

    public class FlatTrip
    {
        public int Id { get; set; }
        public int StartX { get; set; }
        public int StartY { get; set; }
        public decimal FareAmount { get; set; }
        public string? FareCurrency { get; set; }
        public string? HomeCity { get; set; }
        public int EndX { get; set; }
        public int EndY { get; set; }
        public string? GuideName { get; set; }
        public int GuideAge { get; set; }
    }

    public class Trip
    {
        public int Id { get; set; }
        public Point Start { get; set; }
        public Point? End { get; set; }
        public Money Fare { get; set; }
        public Address Home { get; set; }
        public Person? Guide { get; set; }
    }

    [Fact]
    public void AFlatObjectPutsThemTogether()
    {
        Trip trip = Mapper<Trip>.Map(new FlatTrip
        {
            Id = 1, StartX = 2, StartY = 3, EndX = 4, EndY = 5, FareAmount = 6, FareCurrency = "NOK", HomeCity = "Oslo", GuideName = "Ada", GuideAge = 7,
        });

        Assert.Equal((1, new Point(2, 3), new Point(4, 5)), (trip.Id, trip.Start, trip.End));
        Assert.Equal((6m, "NOK", "Oslo", new Person("Ada", 7)), (trip.Fare.Amount, trip.Fare.Currency, trip.Home.City, trip.Guide));
        Assert.Empty(Mapper<FlatTrip, Trip>.UnmappedMembers);
    }

#if NET
    [Fact]
    public void AQueryPutsThemTogether()
    {
        FlatTrip[] flat = [new() { Id = 1, StartX = 2, StartY = 3, EndX = 4, EndY = 5, FareAmount = 6, FareCurrency = "NOK", HomeCity = "Oslo", GuideName = "Ada", GuideAge = 7 }];
        Trip trip = flat.AsQueryable().Select(Mapper<FlatTrip, Trip>.Projection).Single();

        Assert.Equal((new Point(2, 3), new Point(4, 5)), (trip.Start, trip.End));
        Assert.Equal((6m, "NOK", "Oslo", new Person("Ada", 7)), (trip.Fare.Amount, trip.Fare.Currency, trip.Home.City, trip.Guide));
    }
#endif

    private static DataRow Row(params (string Name, object? Value)[] values)
    {
        DataTable table = new();

        foreach ((string name, object? value) in values)
        {
            table.Columns.Add(name, value is null or string ? typeof(string) : value.GetType());
        }

        return table.Rows.Add([.. values.Select(value => value.Value ?? DBNull.Value)]);
    }

    [Fact]
    public void FillingAnObjectKeepsWhatTheRowDoesNotHave()
    {
        Order order = new()
        {
            Address = new Address { City = "Old", Street = "Kept" },
            Billing = new Address { City = "Old", Street = "Kept" },
            Origin = new Point(1, 2),
            Total = new Money(3, "NOK"),
            Box = new Box { Name = "kept", Low = new Point(4, 5), High = new Point(6, 7) },
            Site = new Site { Floor = 8, Room = new Room { Number = 9, Door = new Point(1, 1) } },
            Buyer = new Person("Ada", 40) { Title = "Dr" },
            Count = new Counted { Step = 1, Value = 2 },
        };
        Room room = order.Site.Room!;

        Mapper<Order>.Map(
            Row(("AddressCity", "New"), ("BillingCity", "New"), ("OriginY", 20), ("OriginX", null), ("TotalAmount", 30m), ("TotalCurrency", null),
                ("BoxLowX", 40), ("BoxLowY", null), ("BoxHighX", null), ("BoxHighY", 70), ("SiteRoomDoorX", null), ("SiteRoomDoorY", 11),
                ("BuyerName", null), ("BuyerAge", 41), ("CountValue", 3), ("DiscountAmount", null), ("DiscountCurrency", null)),
            order);

        Assert.Equal(("New", "Kept"), (order.Address.City, order.Address.Street));
        Assert.Equal(("New", "Kept"), (order.Billing.Value.City, order.Billing.Value.Street));
        Assert.Equal(new Point(1, 20), order.Origin);
        Assert.Equal((30m, "NOK"), (order.Total.Amount, order.Total.Currency));
        Assert.Equal(("kept", new Point(40, 5), new Point(6, 70)), (order.Box.Name, order.Box.Low, order.Box.High));
        Assert.Same(room, order.Site.Room);
        Assert.Equal((8, 9, new Point(1, 11)), (order.Site.Floor, room.Number, room.Door));
        Assert.Equal(new Person("Ada", 41) { Title = "Dr" }, order.Buyer);
        Assert.Equal((1, 3), (order.Count.Step, order.Count.Value));
        Assert.Null(order.Discount);
    }

    [Fact]
    public void FillingAnObjectThatHoldsNoneMakesThem()
    {
        Order order = Mapper<Order>.Map(Row(("BillingCity", "New"), ("SiteRoomDoorX", 1), ("SiteRoomDoorY", 2), ("BuyerName", "Ada"), ("BuyerAge", 3)), new Order());

        Assert.Equal("New", order.Billing!.Value.City);
        Assert.Equal(new Point(1, 2), order.Site.Room!.Door);
        Assert.Equal(new Person("Ada", 3), order.Buyer);
    }

    public class Invoice
    {
        public int Id { get; set; }
        public Point Place { get; set; }
        public List<InvoiceLine> Lines { get; set; } = [];
    }

    public class InvoiceLine
    {
        public int Id { get; set; }
        public Money Price { get; set; }
        public Address? From { get; set; }
    }

    [Fact]
    public void FoldingPutsThemTogether()
    {
        (string, object?)[] One(int id, int line, decimal amount, string? city)
            => [("Id", id), ("PlaceX", id), ("PlaceY", 9), ("LinesId", line), ("LinesPriceAmount", amount), ("LinesPriceCurrency", "NOK"), ("LinesFromCity", city)];

        (string Name, object? Value)[][] rows = [One(1, 1, 10, "Oslo"), One(1, 2, 20, null), One(2, 1, 30, "Bergen")];
        using DataTable table = Table(rows);

        Check(Mapper<Invoice>.MapAll(table));
        Check(Mapper<Invoice>.MapAll(rows.Select(row => row.ToDictionary(value => value.Name, value => value.Value)).ToList()));

        static void Check(List<Invoice> invoices)
        {
            Assert.Equal([new Point(1, 9), new Point(2, 9)], invoices.Select(invoice => invoice.Place));
            Assert.Equal([10m, 20m, 30m], invoices.SelectMany(invoice => invoice.Lines).Select(line => line.Price.Amount));
            Assert.Equal(["Oslo", null, "Bergen"], invoices.SelectMany(invoice => invoice.Lines).Select(line => line.From?.City));
        }
    }

    public record Shipment(int Id, Point From, Person? Driver);

    public readonly struct Leg(int id, Point from)
    {
        public int Id { get; } = id;
        public Point From { get; } = from;
    }

    [Fact]
    public void AParameterOfTheOutermostConstructorIsPutTogetherToo()
    {
        DataRow row = Row(("Id", 1), ("FromX", 2), ("DriverAge", 5), ("DriverName", "Ada"), ("FromY", 3));

        Assert.Equal(new Shipment(1, new Point(2, 3), new Person("Ada", 5)), Mapper<Shipment>.Map(row));
        Assert.Null(Mapper<Shipment>.Map(Row(("Id", 1), ("FromX", 2), ("FromY", 3), ("DriverName", null), ("DriverAge", null))).Driver);
        Assert.Equal((1, new Point(2, 3)), (Mapper<Leg>.Map(row).Id, Mapper<Leg>.Map(row).From));
    }

    public readonly struct Hidden
    {
        private Hidden(int value) => Value = value;

        public int Value { get; }

        public static Hidden Of(int value) => new(value);
    }

    public class Holder
    {
        public int Id { get; set; }
        public Hidden Hidden { get; set; }
    }

    public class Payment
    {
        public int Id { get; set; }
        public Money Total { get; set; }
    }

    public class PaymentWithoutTotal
    {
        public int Id { get; set; }
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public Money Total { get; set; }
    }

    [Fact]
    public void AStructThatCannotBeMadeOfWhatIsThereIsLeftAlone()
    {
        Holder held = Mapper<Holder>.Map(Row(("Id", 1), ("HiddenValue", 2)));
        Assert.Equal((1, 0), (held.Id, held.Hidden.Value));

        Holder filled = new() { Hidden = Hidden.Of(7) };
        Mapper<Holder>.Map(Row(("Id", 1), ("HiddenValue", 2)), filled);
        Assert.Equal((1, 7), (filled.Id, filled.Hidden.Value));

        Assert.Equal(1, Mapper<PaymentWithoutTotal>.Map(Row(("Id", 1), ("TotalAmount", 2m))).Id);
    }

    [Fact]
    public void AStructIsMadeWithTheDefaultsOfWhatIsNotThere()
    {
        Payment made = Mapper<Payment>.Map(Row(("Id", 1), ("TotalAmount", 2m)));
        Assert.Equal((2m, null), (made.Total.Amount, made.Total.Currency));

        Payment filled = new() { Total = new Money(3, "NOK") };
        Mapper<Payment>.Map(Row(("Id", 1), ("TotalAmount", 2m)), filled);
        Assert.Equal((2m, "NOK"), (filled.Total.Amount, filled.Total.Currency));

        Payment none = Mapper<Payment>.Map(Row(("Id", 1), ("TotalAmount", null)), new Payment { Total = new Money(3, "NOK") });
        Assert.Equal((3m, "NOK"), (none.Total.Amount, none.Total.Currency));
        Assert.Equal(1, Mapper<Payment>.Map(Row(("Id", 1))).Id);
    }

    [Fact]
    public void AConstructorThatRefusesADefaultLeavesTheMemberAlone()
    {
        DataRow row = Row(("RangeFrom", 3), ("LabelCity", "Oslo"), ("Id", 4));
        Guarded read = Mapper<Guarded>.Map(row);

        Assert.Equal((4, 0, 0), (read.Id, read.Range.From, read.Range.To));
        Assert.Null(read.Label);

        // What the holder has stands in for the default.
        Guarded filled = new() { Range = new Range(1, 5), Label = new Label("Bergen", "Main") };
        Mapper<Guarded>.Map(row, filled);
        Assert.Equal((4, 3, 5, "Oslo", "Main"), (filled.Id, filled.Range.From, filled.Range.To, filled.Label.City, filled.Label.Street));
    }

    [Fact]
    public void AConstructorThatFailsIsReportedWithTheTypeItMakes()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Guarded>.Map(Row(("RangeFrom", 3), ("RangeTo", 2))));

        Assert.Contains("Range could not be constructed", error.Message);
        Assert.Contains("ends before it starts", error.Message);
    }

    public readonly struct Range
    {
        public Range(int from, int to)
        {
            if (to < from)
            {
                throw new ValidationException("The range ends before it starts.");
            }

            (From, To) = (from, to);
        }

        public int From { get; }
        public int To { get; }
    }

    public class Label(string city, string street)
    {
        public string City { get; } = city ?? throw new ArgumentNullException(nameof(city));
        public string Street { get; } = street ?? throw new ArgumentNullException(nameof(street));
    }

    public class Guarded
    {
        public int Id { get; set; }
        public Range Range { get; set; }
        public Label? Label { get; set; }
    }

    public struct L5 { public int V { get; set; } }

    public struct L4 { public L5 E { get; set; } public int V { get; set; } }

    public struct L3 { public L4 D { get; set; } }

    public struct L2 { public L3 C { get; set; } }

    public class L1 { public L2 B { get; set; } }

    [Fact]
    public void TheyAreFourObjectsDeepAtMostAndADeeperOneIsLeftAlone()
    {
        Assert.Equal(1, Mapper<L2Holder>.Map(Row(("BCDV", 1))).B.C.D.V);

        L4 last = Mapper<L1>.Map(Row(("BCDEV", 1), ("BCDV", 2))).B.C.D;
        Assert.Equal((0, 2), (last.E.V, last.V));
    }

    public class L2Holder { public L2 B { get; set; } }

    public class Endpoint(IPAddress address, int port)
    {
        public Endpoint(long address, int port)
            : this(new IPAddress(address), port)
        {
        }

        public IPAddress Address { get; set; } = address;

        public int Port { get; set; } = port;
    }

    public class Service
    {
        public IPEndPoint? Listen { get; set; }
        public Endpoint? Admin { get; set; }
        public (int From, int To) Hours { get; set; }
        public KeyValuePair<string, int> Limit { get; set; }
    }

    [Fact]
    public void OfTwoConstructorsTheOneThatTakesWhatTheMembersHoldIsUsed()
    {
        Service written = new()
        {
            Listen = new IPEndPoint(IPAddress.Loopback, 80),
            Admin = new Endpoint(IPAddress.IPv6Loopback, 81),
            Hours = (8, 16),
            Limit = new("a", 2),
        };

        using MemoryStream csv = new(Mapper.Write(written, Csv.ToUtf8()));
        Service read = Mapper<Service>.Map(Csv.From(csv))!;

        Assert.Equal(written.Listen, read.Listen);
        Assert.Equal((IPAddress.IPv6Loopback, 81), (read.Admin!.Address, read.Admin.Port));
        Assert.Equal((written.Hours, written.Limit), (read.Hours, read.Limit));
    }
}
