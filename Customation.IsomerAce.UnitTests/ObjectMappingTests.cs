namespace Customation.IsomerAce.UnitTests;

public class ObjectMappingTests
{
    public enum Level
    {
        Low = 1,
        High = 2,
    }

    public enum LevelDto : byte
    {
        Low = 1,
        High = 2,
    }

    private class Address
    {
        public string? Street { get; set; }
        public string? City { get; set; }
    }

    private record AddressDto(string? Street, string? City);

    private class Customer
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public Address? Address { get; set; }
    }

    private class OrderLine
    {
        public string? Product { get; set; }
        public int Quantity { get; set; }
        public decimal Price { get; set; }
    }

    private class OrderLineDto
    {
        public string? Product { get; set; }
        public long Quantity { get; set; }
        public decimal Price { get; set; }
    }

    private class Order
    {
        public int Id { get; set; }
        public DateTime Placed { get; set; }
        public Customer? Customer { get; set; }
        public List<OrderLine>? Lines { get; set; }
        public int[] Tags = [];
        public Level Level { get; set; }
        public Level SecondLevel { get; set; }
        public int? Discount { get; set; }
        public int Rating { get; set; }
        public string? Total { get; set; }
        public Address? ShipTo { get; set; }
        public Order? Previous { get; set; }
        public string Secret { get; set; } = "source secret";
    }

    private class OrderDto
    {
        public long Id { get; set; }
        public DateTime Placed { get; set; }
        public int CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerAddressCity { get; set; }
        public OrderLineDto[]? Lines { get; set; }
        public HashSet<long>? Tags { get; set; }
        public LevelDto Level { get; set; }
        public string? SecondLevel { get; set; }
        public int Discount { get; set; } = -1;
        public int? Rating { get; set; }
        public decimal Total { get; set; }
        public AddressDto? ShipTo { get; set; }
        public OrderDto? Previous { get; set; }
        public string Secret { get; set; } = "target secret";
        public string NoSource { get; set; } = "untouched";
        public string? Summary { get; set; }
    }

    private static Order Sample() => new()
    {
        Id = 7,
        Placed = new DateTime(2026, 12, 15),
        Customer = new Customer { Id = 3, Name = "Ada", Address = new Address { Street = "1 Main St", City = "Oslo" } },
        Lines =
        [
            new OrderLine { Product = "Anvil", Quantity = 2, Price = 149.90m },
            new OrderLine { Product = "Hammer", Quantity = 1, Price = 19.50m },
        ],
        Tags = [1, 2, 2],
        Level = Level.High,
        SecondLevel = Level.Low,
        Discount = 5,
        Rating = 4,
        Total = "319.30",
        ShipTo = new Address { Street = "2 Side St", City = "Bergen" },
        Previous = new Order { Id = 6 },
    };

    static ObjectMappingTests()
    {
        Mapper<Order, OrderDto>.Configure(map => map
            .Ignore(dto => dto.Secret)
            .Set(dto => dto.Summary, order => $"{order.Lines?.Count ?? 0} lines"));
    }

    [Fact]
    public void MapsMembersByNameWithConversions()
    {
        OrderDto dto = Mapper<Order, OrderDto>.Map(Sample());

        Assert.Equal(7L, dto.Id);
        Assert.Equal(new DateTime(2026, 12, 15), dto.Placed);
        Assert.Equal(LevelDto.High, dto.Level);
        Assert.Equal("Low", dto.SecondLevel);
        Assert.Equal(5, dto.Discount);
        Assert.Equal(4, dto.Rating);
        Assert.Equal(319.30m, dto.Total);
        Assert.Equal("untouched", dto.NoSource);
    }

    [Fact]
    public void FlattensPathsThroughNestedObjects()
    {
        OrderDto dto = Mapper<Order, OrderDto>.Map(Sample());

        Assert.Equal(3, dto.CustomerId);
        Assert.Equal("Ada", dto.CustomerName);
        Assert.Equal("Oslo", dto.CustomerAddressCity);
    }

    [Fact]
    public void MapsCollectionsAndNestedObjects()
    {
        OrderDto dto = Mapper<Order, OrderDto>.Map(Sample());

        Assert.Equal(2, dto.Lines!.Length);
        Assert.Equal(("Anvil", 2L, 149.90m), (dto.Lines[0].Product, dto.Lines[0].Quantity, dto.Lines[0].Price));
        Assert.Equal(("Hammer", 1L, 19.50m), (dto.Lines[1].Product, dto.Lines[1].Quantity, dto.Lines[1].Price));
        Assert.Equal([1L, 2L], dto.Tags!.Order());
        Assert.Equal(new AddressDto("2 Side St", "Bergen"), dto.ShipTo);
        Assert.Equal(6L, dto.Previous!.Id);
        Assert.Null(dto.Previous.Previous);
    }

    [Fact]
    public void NullsOnTheSourceGiveDefaults()
    {
        OrderDto dto = Mapper<Order, OrderDto>.Map(new Order { Id = 1 });

        Assert.Equal(1L, dto.Id);
        Assert.Equal(0, dto.CustomerId);
        Assert.Null(dto.CustomerName);
        Assert.Null(dto.CustomerAddressCity);
        Assert.Null(dto.Lines);
        Assert.Empty(dto.Tags!);
        Assert.Equal(0, dto.Discount);
        Assert.Equal(0m, dto.Total);
        Assert.Null(dto.ShipTo);
        Assert.Null(dto.Previous);
        Assert.Null(Mapper<Order, OrderDto>.Map(null!));
    }

    [Fact]
    public void HonoursConfiguration()
    {
        OrderDto dto = Mapper<Order, OrderDto>.Map(Sample());

        Assert.Equal("target secret", dto.Secret);
        Assert.Equal("2 lines", dto.Summary);
    }

    [Fact]
    public void MapsOntoAnExistingObject()
    {
        OrderDto existing = new() { NoSource = "kept", Discount = 99 };

        OrderDto returned = Mapper<Order, OrderDto>.Map(Sample(), existing);

        Assert.Same(existing, returned);
        Assert.Equal(7L, existing.Id);
        Assert.Equal("Ada", existing.CustomerName);
        Assert.Equal(5, existing.Discount);
        Assert.Equal("kept", existing.NoSource);
        Assert.Equal("target secret", existing.Secret);
    }

    [Fact]
    public void MapsWhenOnlyTheRuntimeTypeIsKnown()
    {
        object source = Sample();

        OrderDto dto = Mapper<OrderDto>.Map((object)source);
        AddressDto address = Mapper<AddressDto>.Map((object)new Address { City = "Oslo" });

        Assert.Equal("Ada", dto.CustomerName);
        Assert.Equal(new AddressDto(null, "Oslo"), address);
    }

    [Fact]
    public void MapsLists()
    {
        List<OrderLineDto> lines = Mapper<OrderLine, OrderLineDto>.MapAll(Sample().Lines!);

        Assert.Equal(["Anvil", "Hammer"], lines.Select(line => line.Product));
    }

    [Fact]
    public void MapsSingleValuesAndCollectionsDirectly()
    {
        Assert.Equal(5L, Mapper<int, long>.Map(5));
        Assert.Equal(Level.High, Mapper<string, Level>.Map("high"));
        Assert.Equal("High", Mapper<Level, string>.Map(Level.High));
        Assert.Equal(2, Mapper<Level, int>.Map(Level.High));
        Assert.Null(Mapper<int?, long?>.Map(null));
        Assert.Equal(5L, Mapper<int?, long?>.Map(5));
        Assert.Equal([1L, 2L], Mapper<int[], List<long>>.Map([1, 2]));
        Assert.Equal(["1", "2"], Mapper<List<int>, string[]>.Map([1, 2]));
    }

    private class Mismatch
    {
        public Address? Product { get; set; }
    }

    [Fact]
    public void AMemberWithNoConversionIsAnErrorWhenCompiled()
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => Mapper<Mismatch, OrderLine>.Map(new Mismatch()));

        Assert.Contains("OrderLine.Product", exception.Message);
        Assert.Contains("Address", exception.Message);
    }
}
