namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Object mapping beyond flat copies: the reverse of flattening, dictionaries,
/// derived types, graphs with cycles, and the check for unfilled members.
/// </summary>
public class ObjectGraphTests
{
    private class Address
    {
        public string? City { get; set; }
        public string? Street { get; set; }
    }

    private class Customer
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public Address? Address { get; set; }
    }

    private class Order
    {
        public int Id { get; set; }
        public Customer? Customer { get; set; }
        public Address? ShipTo { get; set; }
        public string Note { get; set; } = "none";
    }

    private class FlatOrder
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerAddressCity { get; set; }
    }

    [Fact]
    public void APairMapsBothWaysWithoutConfiguration()
    {
        Order order = new()
        {
            Id = 7,
            Customer = new Customer { Id = 3, Name = "Ada", Address = new Address { City = "Oslo", Street = "1 Main St" } },
        };

        FlatOrder flat = Mapper<Order, FlatOrder>.Map(order);
        Order back = Mapper<FlatOrder, Order>.Map(flat);

        Assert.Equal((7, 3, "Ada", "Oslo"), (flat.Id, flat.CustomerId, flat.CustomerName, flat.CustomerAddressCity));
        Assert.Equal(7, back.Id);
        Assert.Equal((3, "Ada"), (back.Customer!.Id, back.Customer.Name));
        Assert.Equal("Oslo", back.Customer.Address!.City);
        Assert.Null(back.Customer.Address.Street);
        Assert.Null(back.ShipTo);
        Assert.Equal("none", back.Note);
    }

    [Fact]
    public void ListsTheMembersNothingFills()
    {
        Assert.Empty(Mapper<Order, FlatOrder>.UnmappedMembers);
        Mapper<Order, FlatOrder>.AssertMapped();

        Assert.Equal(["ShipTo", "Note"], Mapper<FlatOrder, Order>.UnmappedMembers);
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(Mapper<FlatOrder, Order>.AssertMapped);
        Assert.Contains("ShipTo, Note", exception.Message);
    }

    private class Stock
    {
        public Dictionary<string, int> Counts { get; set; } = [];
        public Dictionary<int, Address> Sites { get; set; } = [];
        public Dictionary<string, int>? Missing { get; set; }
    }

    private record AddressDto(string? City, string? Street);

    private class StockDto
    {
        public Dictionary<string, long>? Counts { get; set; }
        public IReadOnlyDictionary<string, AddressDto>? Sites { get; set; }
        public IDictionary<string, int>? Missing { get; set; }
    }

    [Fact]
    public void MapsDictionariesByKeyAndValue()
    {
        Stock stock = new()
        {
            Counts = { ["anvil"] = 2, ["hammer"] = 5 },
            Sites = { [1] = new Address { City = "Oslo" }, [2] = new Address { City = "Bergen" } },
        };

        StockDto dto = Mapper<Stock, StockDto>.Map(stock);

        Assert.Equal(new Dictionary<string, long> { ["anvil"] = 2, ["hammer"] = 5 }, dto.Counts);
        Assert.Equal(new AddressDto("Oslo", null), dto.Sites!["1"]);
        Assert.Equal(new AddressDto("Bergen", null), dto.Sites["2"]);
        Assert.Null(dto.Missing);
    }

    private abstract class Shape
    {
        public string? Name { get; set; }
    }

    private class Circle : Shape
    {
        public double Radius { get; set; }
    }

    private class Square : Shape
    {
        public double Side { get; set; }
    }

    private class RoundedSquare : Square
    {
        public double Corner { get; set; }
    }

    private class Triangle : Shape;

    private abstract class ShapeDto
    {
        public string? Name { get; set; }
    }

    private class CircleDto : ShapeDto
    {
        public double Radius { get; set; }
    }

    private class SquareDto : ShapeDto
    {
        public double Side { get; set; }
    }

    private class RoundedSquareDto : SquareDto
    {
        public double Corner { get; set; }
    }

    private class Drawing
    {
        public Shape? Main { get; set; }
        public List<Shape> Shapes { get; set; } = [];
    }

    private class DrawingDto
    {
        public ShapeDto? Main { get; set; }
        public ShapeDto[]? Shapes { get; set; }
    }

    static ObjectGraphTests()
    {
        Mapper<Shape, ShapeDto>.Configure(map => map
            .Derived<Square, SquareDto>()
            .Derived<Circle, CircleDto>()
            .Derived<RoundedSquare, RoundedSquareDto>());

        Mapper<Parent, ParentDto>.Configure(map => map.PreserveReferences());
    }

    [Fact]
    public void MapsToTheDerivedTypeOfEachObject()
    {
        Drawing drawing = new()
        {
            Main = new Circle { Name = "sun", Radius = 2 },
            Shapes =
            [
                new Square { Name = "box", Side = 3 },
                new RoundedSquare { Name = "tile", Side = 4, Corner = 0.5 },
                new Circle { Name = "dot", Radius = 1 },
            ],
        };

        DrawingDto dto = Mapper<Drawing, DrawingDto>.Map(drawing);

        CircleDto main = Assert.IsType<CircleDto>(dto.Main);
        Assert.Equal(("sun", 2.0), (main.Name, main.Radius));
        Assert.Equal([typeof(SquareDto), typeof(RoundedSquareDto), typeof(CircleDto)], dto.Shapes!.Select(shape => shape.GetType()));
        Assert.Equal(0.5, ((RoundedSquareDto)dto.Shapes![1]).Corner);
        Assert.Equal(4, ((RoundedSquareDto)dto.Shapes[1]).Side);
    }

    [Fact]
    public void AnUnregisteredDerivedSourceOfAnAbstractTargetIsAnError()
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => Mapper<Shape, ShapeDto>.Map(new Triangle()));

        Assert.Contains("Triangle", exception.Message);
    }

    [Fact]
    public void FillsAnExistingObjectThroughItsDerivedPair()
    {
        ShapeDto existing = new CircleDto { Name = "old", Radius = 1 };

        Mapper<Shape, ShapeDto>.Map(new Circle { Name = "new", Radius = 9 }, existing);

        Assert.Equal(("new", 9.0), (existing.Name, ((CircleDto)existing).Radius));
    }

    private class Parent
    {
        public string? Name { get; set; }
        public List<Child> Children { get; set; } = [];
        public Child? Favourite { get; set; }
    }

    private class Child
    {
        public string? Name { get; set; }
        public Parent? Parent { get; set; }
    }

    private class ParentDto
    {
        public string? Name { get; set; }
        public List<ChildDto>? Children { get; set; }
        public ChildDto? Favourite { get; set; }
    }

    private class ChildDto
    {
        public string? Name { get; set; }
        public ParentDto? Parent { get; set; }
    }

    [Fact]
    public void MapsGraphsWithCyclesWhenReferencesArePreserved()
    {
        Parent parent = new() { Name = "Ada" };
        parent.Children.Add(new Child { Name = "Byron", Parent = parent });
        parent.Children.Add(new Child { Name = "Anne", Parent = parent });
        parent.Favourite = parent.Children[1];

        ParentDto dto = Mapper<Parent, ParentDto>.Map(parent);
        ParentDto again = Mapper<Parent, ParentDto>.Map(parent);
        ChildDto fromChild = Mapper<Child, ChildDto>.Map(parent.Children[0]);

        Assert.Equal(["Byron", "Anne"], dto.Children!.Select(child => child.Name));
        Assert.All(dto.Children!, child => Assert.Same(dto, child.Parent));
        Assert.Equal("Anne", dto.Favourite!.Name);
        Assert.NotSame(dto, again);
        Assert.Equal("Ada", fromChild.Parent!.Name);
        Assert.Equal(2, fromChild.Parent.Children!.Count);
    }
}
