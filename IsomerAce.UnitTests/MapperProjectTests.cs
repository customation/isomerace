using System.Collections;
using System.Linq.Expressions;

namespace IsomerAce.UnitTests;

/// <summary><c>Mapper&lt;T&gt;.Project</c>: a query's elements as <c>T</c>, by the compiled method or by the expression.</summary>
public sealed class MapperProjectTests
{
    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }
    }

    public sealed class OrderDto
    {
        public int Id { get; set; }

        public string? Customer { get; set; }
    }

    public sealed class Tagged
    {
        public string? Label { get; set; }
    }

    public sealed class TaggedDto
    {
        public string? Label { get; set; }
    }

    /// <summary>A query whose provider is not one over objects in memory, and which keeps what it is asked to build.</summary>
    private sealed class RecordingQuery<T> : IQueryable<T>, IQueryProvider
    {
        public Expression? Built { get; private set; }

        public Type ElementType => typeof(T);

        public Expression Expression => Expression.Constant(this);

        public IQueryProvider Provider => this;

        public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            Built = expression;
            return Array.Empty<TElement>().AsQueryable();
        }

        public object Execute(Expression expression) => throw new NotSupportedException();

        public TResult Execute<TResult>(Expression expression) => throw new NotSupportedException();

        public IEnumerator<T> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }

    [Fact]
    public void AQueryOverObjectsInMemoryGivesTheMappedObjects()
    {
        IQueryable<Order> orders = new[] { new Order { Id = 1, Customer = "Ada" }, new Order { Id = 2, Customer = "Bob" } }.AsQueryable();

        List<OrderDto> dtos = Mapper<OrderDto>.Project(orders.Where(order => order.Id > 1)).ToList();

        OrderDto only = Assert.Single(dtos);
        Assert.Equal((2, "Bob"), (only.Id, only.Customer));
    }

    [Fact]
    public void AProviderThatTranslatesGetsTheProjectionOfThePairAsAnExpression()
    {
        RecordingQuery<Order> query = new();

        _ = Mapper<OrderDto>.Project(query);

        MethodCallExpression select = Assert.IsAssignableFrom<MethodCallExpression>(query.Built);
        Assert.Equal("Select", select.Method.Name);
        LambdaExpression lambda = (LambdaExpression)((UnaryExpression)select.Arguments[1]).Operand;
        Assert.Same(Mapper<Order, OrderDto>.Projection, lambda);
    }

    [Fact]
    public void ATargetThatIsSetByAnExpressionIsProjected()
    {
        Mapper<Tagged, TaggedDto>.Configure(map => map.SetExpression(dto => dto.Label, tagged => tagged.Label + "!"));

        RecordingQuery<Tagged> query = new();
        _ = Mapper<TaggedDto>.Project(query);

        Assert.Contains("!", Mapper<Tagged, TaggedDto>.Projection.ToString());
    }

    [Fact]
    public void ANullQueryIsRefused()
        => Assert.Throws<ArgumentNullException>(() => Mapper<OrderDto>.Project<Order>(null!));
}
