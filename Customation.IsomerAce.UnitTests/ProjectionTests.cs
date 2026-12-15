using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// The mapping as an expression inside a query. Entity Framework Core on an
/// in-memory SQLite database stands in for "a provider that translates".
/// </summary>
public sealed class ProjectionTests : IDisposable
{
    public enum Status
    {
        Open = 1,
        Shipped = 2,
    }

    public class Customer
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? City { get; set; }
        public string? Secret { get; set; }
    }

    public class Order
    {
        public int Id { get; set; }
        public Status Status { get; set; }
        public string? InternalNote { get; set; }
        public int? CustomerId { get; set; }
        public Customer? Customer { get; set; }
        public List<OrderLine> Lines { get; set; } = [];
    }

    public class OrderLine
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
        public string Product { get; set; } = "";
        public int Quantity { get; set; }
        public double Price { get; set; }
    }

    public record LineDto(string Product, int Quantity);

    public class CustomerDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    public class OrderDto
    {
        public int Id { get; set; }
        public int Status { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerCity { get; set; }
        public CustomerDto? Customer { get; set; }
        public List<LineDto>? Lines { get; set; }
        public double Total { get; set; }
    }

    public class OrderSummary
    {
        public int Id { get; set; }
        public string? CustomerName { get; set; }
        public string? Label { get; set; }
    }

    private sealed class Shop(DbContextOptions<Shop> options) : DbContext(options)
    {
        public DbSet<Order> Orders => Set<Order>();
    }

    static ProjectionTests()
    {
        Mapper<Order, OrderDto>.Configure(map => map
            .SetExpression(dto => dto.Total, order => order.Lines.Sum(line => line.Quantity * line.Price)));

        Mapper<Order, OrderSummary>.Configure(map => map
            .Set(summary => summary.Label, order => $"#{order.Id}"));
    }

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Shop _shop;

    public ProjectionTests()
    {
        _connection.Open();
        _shop = new Shop(new DbContextOptionsBuilder<Shop>().UseSqlite(_connection).Options);
        _shop.Database.EnsureCreated();

        _shop.Orders.AddRange(
            new Order
            {
                Id = 1,
                Status = Status.Shipped,
                InternalNote = "fragile",
                Customer = new Customer { Id = 5, Name = "Ada", City = "Oslo", Secret = "x" },
                Lines =
                [
                    new OrderLine { Id = 1, Product = "Anvil", Quantity = 2, Price = 10.5 },
                    new OrderLine { Id = 2, Product = "Hammer", Quantity = 1, Price = 4 },
                ],
            },
            new Order { Id = 2, Status = Status.Open });

        _shop.SaveChanges();
        _shop.ChangeTracker.Clear();
    }

    public void Dispose()
    {
        _shop.Dispose();
        _connection.Dispose();
    }

    private static void AssertOrders(List<OrderDto> orders)
    {
        Assert.Equal(2, orders.Count);

        OrderDto first = orders[0], second = orders[1];
        Assert.Equal((1, 2, "Ada", "Oslo", 25.0), (first.Id, first.Status, first.CustomerName, first.CustomerCity, first.Total));
        Assert.Equal((5, "Ada"), (first.Customer!.Id, first.Customer.Name));
        Assert.Equal([new LineDto("Anvil", 2), new LineDto("Hammer", 1)], first.Lines!.OrderBy(line => line.Product));

        Assert.Equal((2, 1, null, null, 0.0), (second.Id, second.Status, second.CustomerName, second.CustomerCity, second.Total));
        Assert.Null(second.Customer);
        Assert.Empty(second.Lines!);
    }

    [Fact]
    public void AQueryIsMappedByTheDatabase()
    {
        IQueryable<OrderDto> query = _shop.Orders.OrderBy(order => order.Id).MapTo<Order, OrderDto>();

        AssertOrders(query.ToList());
        AssertOrders(_shop.Orders.OrderBy(order => order.Id).Select(Mapper<Order, OrderDto>.Projection).ToList());
    }

    [Fact]
    public void TheQueryFetchesOnlyWhatTheTargetNeeds()
    {
        string sql = _shop.Orders.MapTo<OrderDto>().ToQueryString();

        Assert.Contains("\"Name\"", sql);
        Assert.Contains("\"Product\"", sql);
        Assert.DoesNotContain("Secret", sql);
        Assert.DoesNotContain("InternalNote", sql);
        Assert.DoesNotContain("\"o0\".\"Price\"", sql);
        Assert.Contains("SUM(", sql);
    }

    [Fact]
    public void AQueryOverObjectsInMemoryUsesTheCompiledMapper()
    {
        List<Order> orders = _shop.Orders.Include(order => order.Customer).Include(order => order.Lines)
            .OrderBy(order => order.Id).ToList();

        AssertOrders(orders.AsQueryable().MapTo<Order, OrderDto>().ToList());
        AssertOrders(orders.AsQueryable().Where(order => order.Id > 0).MapTo<OrderDto>().ToList());
    }

    [Fact]
    public void AMemberSetByAFunctionCannotGoIntoAQuery()
    {
        Assert.Equal("#1", Mapper<Order, OrderSummary>.Map(new Order { Id = 1 }).Label);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(
            () => _shop.Orders.MapTo<Order, OrderSummary>());

        Assert.Contains("OrderSummary.Label", exception.Message);
        Assert.Contains("SetExpression", exception.Message);
    }
}
