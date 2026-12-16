using System.Collections;
using System.Linq.Expressions;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// The two branches of <see cref="QueryableExtensions.MapTo{TSource, TTarget}"/> that need no database: a query over
/// objects in memory is mapped by the compiled mapper, and a query whose provider translates refuses a member
/// that is set by a function.
/// </summary>
public sealed class QueryMappingTests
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
    }

    public class Order
    {
        public int Id { get; set; }
        public Status Status { get; set; }
        public Customer? Customer { get; set; }
        public List<OrderLine> Lines { get; set; } = [];
    }

    public class OrderLine
    {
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
        public string? Label { get; set; }
    }

    static QueryMappingTests()
    {
        Mapper<Order, OrderDto>.Configure(map => map
            .SetExpression(dto => dto.Total, order => order.Lines.Sum(line => line.Quantity * line.Price)));

        Mapper<Order, OrderSummary>.Configure(map => map
            .Set(summary => summary.Label, order => $"#{order.Id}"));
    }

    private static List<Order> Orders() =>
    [
        new Order
        {
            Id = 1,
            Status = Status.Shipped,
            Customer = new Customer { Id = 5, Name = "Ada", City = "Oslo" },
            Lines =
            [
                new OrderLine { Product = "Anvil", Quantity = 2, Price = 10.5 },
                new OrderLine { Product = "Hammer", Quantity = 1, Price = 4 },
            ],
        },
        new Order { Id = 2, Status = Status.Open },
    ];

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
    public void AQueryOverObjectsInMemoryUsesTheCompiledMapper()
    {
        List<Order> orders = Orders();

        AssertOrders(orders.AsQueryable().MapTo<Order, OrderDto>().ToList());
        AssertOrders(orders.AsQueryable().Where(order => order.Id > 0).MapTo<OrderDto>().ToList());
    }

    [Fact]
    public void AMemberSetByAFunctionCannotGoIntoAQuery()
    {
        Assert.Equal("#1", Mapper<Order, OrderSummary>.Map(new Order { Id = 1 }).Label);

        NotSupportedException exception = Assert.Throws<NotSupportedException>(
            () => new TranslatingQuery<Order>().MapTo<Order, OrderSummary>());

        Assert.Contains("OrderSummary.Label", exception.Message);
        Assert.Contains("SetExpression", exception.Message);
    }

    /// <summary>A query whose provider is not the one for objects in memory, as a database provider's is. It is never run.</summary>
    private sealed class TranslatingQuery<T> : IQueryable<T>, IQueryProvider
    {
        public Type ElementType => typeof(T);

        public Expression Expression => Expression.Constant(this);

        public IQueryProvider Provider => this;

        public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => throw new NotSupportedException();

        public object Execute(Expression expression) => throw new NotSupportedException();

        public TResult Execute<TResult>(Expression expression) => throw new NotSupportedException();

        public IEnumerator<T> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }
}
