using System.ComponentModel.DataAnnotations;
using System.Data;
using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Rows folded into fewer objects: a collection member takes one element per
/// row, and rows with the same key are one object.
/// </summary>
public sealed class FoldTests : IDisposable
{
    private sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public FoldTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Orders (Id integer primary key, Customer text);
            create table Lines (Id integer primary key, OrderId integer, Product text, Quantity integer);
            insert into Orders values (1, 'Ada'), (2, 'Bo'), (3, 'Cy');
            insert into Lines values (10, 1, 'nut', 4), (11, 1, 'bolt', 2), (12, 2, 'gear', 1);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private const string OrdersWithLines = """
        select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
        from Orders o left join Lines l on l.OrderId = o.Id
        """;

    [Fact]
    public void RowsOfAJoinBecomeOrdersThatHoldTheirLines()
    {
        List<Order> orders = _connection.Query<Order>(OrdersWithLines + " order by o.Id, l.Id");

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal(["Ada", "Bo", "Cy"], orders.Select(order => order.Customer));
        Assert.Equal([(10, "nut", 4), (11, "bolt", 2)], orders[0].Lines.Select(line => (line.Id, line.Product!, line.Quantity)));
        Assert.Equal([12], orders[1].Lines.Select(line => line.Id));
        Assert.Empty(orders[2].Lines);
    }

    [Fact]
    public void RowsOfOneOrderNeedNotComeTogether()
    {
        List<Order> orders = _connection.Query<Order>(OrdersWithLines + " order by l.Product");

        // Order 3 has no line, so its row sorts first; then bolt (order 1), gear (order 2), nut (order 1).
        Assert.Equal([3, 1, 2], orders.Select(order => order.Id));
        Assert.Equal([11, 10], orders[1].Lines.Select(line => line.Id));
        Assert.Equal([12], orders[2].Lines.Select(line => line.Id));
    }

    [Fact]
    public void ATableIsFoldedLikeAResult()
    {
        DataTable table = new();
        using (SqliteCommand command = _connection.CreateCommand())
        {
            command.CommandText = OrdersWithLines + " order by o.Id, l.Id";
            using SqliteDataReader reader = command.ExecuteReader();
            table.Load(reader);
        }

        List<Order> fromTable = Mapper<Order>.MapAll(table);
        List<Order> fromRows = Mapper<Order>.MapAll(table.Rows.Cast<DataRow>().ToList());

        Assert.Equal([2, 1, 0], fromTable.Select(order => order.Lines.Count));
        Assert.Equal([2, 1, 0], fromRows.Select(order => order.Lines.Count));
    }

    [Fact]
    public void OneRowOnItsOwnGivesTheOrderWithTheLineItHolds()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = OrdersWithLines + " order by o.Id, l.Id";
        using SqliteDataReader reader = command.ExecuteReader();
        Assert.True(reader.Read());

        Order order = Mapper<Order>.Map(reader);

        Assert.Equal((1, "Ada"), (order.Id, order.Customer));
        Assert.Equal([10], order.Lines.Select(line => line.Id));
    }

    [Fact]
    public void TheFirstOfAFoldedResultHasAllItsLines()
    {
        Order first = _connection.QueryFirst<Order>(OrdersWithLines + " order by o.Id, l.Id");
        Order single = _connection.QuerySingle<Order>(OrdersWithLines + " where o.Id = 1");

        Assert.Equal(2, first.Lines.Count);
        Assert.Equal(2, single.Lines.Count);
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingle<Order>(OrdersWithLines));
    }

    private sealed class Customer
    {
        [Key]
        public string? Name { get; set; }

        public List<Order> Orders { get; } = [];

        public HashSet<Tag> Tags { get; set; } = null!;
    }

    private sealed class Tag
    {
        public int Id { get; set; }

        public string? Text { get; set; }
    }

    [Fact]
    public void CollectionsInsideAndBesideEachOtherAreFoldedByKey()
    {
        _connection.Execute("""
            create table Tags (Id integer primary key, Customer text, Text text);
            insert into Tags values (1, 'Ada', 'vip'), (2, 'Ada', 'eu');
            """);

        List<Customer> customers = _connection.Query<Customer>("""
            select o.Customer as Name,
                   o.Id as OrdersId, o.Customer as OrdersCustomer,
                   l.Id as OrdersLinesId, l.Product as OrdersLinesProduct,
                   t.Id as TagsId, t.Text as TagsText
            from Orders o
            left join Lines l on l.OrderId = o.Id
            left join Tags t on t.Customer = o.Customer
            order by o.Id, l.Id, t.Id
            """);

        Assert.Equal(["Ada", "Bo", "Cy"], customers.Select(customer => customer.Name));

        Customer ada = customers[0];
        Assert.Equal([1], ada.Orders.Select(order => order.Id));
        Assert.Equal(["nut", "bolt"], ada.Orders[0].Lines.Select(line => line.Product));
        Assert.Equal(["eu", "vip"], ada.Tags.Select(tag => tag.Text).Order());

        Assert.Equal([12], customers[1].Orders[0].Lines.Select(line => line.Id));
        Assert.Empty(customers[1].Tags);
        Assert.Empty(customers[2].Orders[0].Lines);
    }

    private sealed class Unkeyed
    {
        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    [Fact]
    public void AClassThatCollectsMustSayWhatIdentifiesIt()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.Query<Unkeyed>(
            "select o.Customer, l.Id as LinesId from Orders o join Lines l on l.OrderId = o.Id"));

        Assert.Contains("Unkeyed.Lines", error.Message);
        Assert.Contains("[Key]", error.Message);
    }

    [Fact]
    public void WithoutColumnsForTheLinesNothingIsFolded()
    {
        List<Order> orders = _connection.Query<Order>("select o.Id, o.Customer from Orders o join Lines l on l.OrderId = o.Id order by o.Id");

        Assert.Equal([1, 1, 2], orders.Select(order => order.Id));
        Assert.All(orders, order => Assert.Empty(order.Lines));
    }

    [Fact]
    public void AnUnbufferedQueryFoldsAsItGoes()
    {
        List<Order> orders = [.. _connection.QueryUnbuffered<Order>(OrdersWithLines + " order by o.Id, l.Id")];

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal([[10, 11], [12], []], orders.Select(order => order.Lines.Select(line => line.Id).ToArray()));
    }

    // ---- Flat objects and dictionaries fold like rows.

    private sealed record FlatRow(int Id, string? Customer, int? LinesId, string? LinesProduct, int? LinesQuantity);

    private static readonly FlatRow[] Flat =
    [
        new(1, "Ada", 10, "nut", 4),
        new(2, "Bo", 12, "gear", 1),
        new(1, "Ada", 11, "bolt", 2),
        new(3, "Cy", null, null, null),
    ];

    [Fact]
    public void AListOfFlatObjectsIsFoldedIntoOrdersWithLines()
    {
        List<Order> orders = Mapper<Order>.MapAll(Flat);

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal(["Ada", "Bo", "Cy"], orders.Select(order => order.Customer));
        Assert.Equal([(10, "nut", 4), (11, "bolt", 2)], orders[0].Lines.Select(line => (line.Id, line.Product!, line.Quantity)));
        Assert.Equal([12], orders[1].Lines.Select(line => line.Id));
        Assert.Empty(orders[2].Lines);

        // The pair that names both types does the same, and so does a lazy sequence.
        Assert.Equal([2, 1, 0], Mapper<FlatRow, Order>.MapAll(Flat.ToList()).Select(order => order.Lines.Count));
        Assert.Equal([2, 1, 0], Mapper<Order>.MapAll(Flat.Where(row => row.Id > 0)).Select(order => order.Lines.Count));
    }

    [Fact]
    public void OneFlatObjectOnItsOwnGivesTheOrderWithTheLineItHolds()
    {
        Order order = Mapper<Order>.Map(Flat[0]);

        Assert.Equal((1, "Ada"), (order.Id, order.Customer));
        Assert.Equal([10], order.Lines.Select(line => line.Id));
        Assert.Empty(Mapper<Order>.Map(Flat[3]).Lines);
    }

    [Fact]
    public void AListOfDictionariesWithTheSameKeysIsFoldedIntoOrdersWithLines()
    {
        List<Dictionary<string, object?>> rows =
        [
            new() { ["Id"] = 1, ["Customer"] = "Ada", ["LinesId"] = 10, ["LinesProduct"] = "nut", ["lines_quantity"] = 4 },
            new() { ["Id"] = 2, ["Customer"] = "Bo", ["LinesId"] = 12, ["LinesProduct"] = "gear", ["lines_quantity"] = 1 },
            new() { ["Id"] = 1, ["Customer"] = "Ada", ["LinesId"] = 11, ["LinesProduct"] = "bolt", ["lines_quantity"] = 2 },
            new() { ["Id"] = 3, ["Customer"] = "Cy", ["LinesId"] = null, ["LinesProduct"] = null, ["lines_quantity"] = null },
        ];

        List<Order> orders = Mapper<Order>.MapAll(rows);

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal([(10, "nut", 4), (11, "bolt", 2)], orders[0].Lines.Select(line => (line.Id, line.Product!, line.Quantity)));
        Assert.Equal([12], orders[1].Lines.Select(line => line.Id));
        Assert.Empty(orders[2].Lines);
    }

    [Fact]
    public void DictionariesWithoutKeysForTheLinesAreMappedOneByOneAsBefore()
    {
        List<Dictionary<string, object?>> rows =
        [
            new() { ["Id"] = 1, ["Customer"] = "Ada" },
            new() { ["Id"] = 1, ["Customer"] = "Ada", ["Extra"] = true },
        ];

        List<Order> orders = Mapper<Order>.MapAll(rows);

        Assert.Equal([1, 1], orders.Select(order => order.Id));
    }
}
