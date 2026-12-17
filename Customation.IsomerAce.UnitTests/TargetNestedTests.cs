namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Objects inside objects: written under a name where the target has one for
/// them, in the place of their member where it has not, and left out where
/// neither is possible; a type that contains itself, and a graph that does.
/// </summary>
public sealed class TargetNestedTests
{
    private sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    private sealed class Customer
    {
        public string? Name { get; set; }

        public Address? Address { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public Customer? Customer { get; set; }

        public decimal Total { get; set; }
    }

    private static Order Sample() => new()
    {
        Id = 1,
        Customer = new Customer { Name = "Ada", Address = new Address { City = "London", Street = "Main St" } },
        Total = 5m,
    };

    [Fact]
    public void AnObjectUnderANameIsWrittenBetweenTheNestedPuts()
    {
        Assert.Equal(
            "{\"Id\":1,\"Customer\":{\"Name\":\"Ada\",\"Address\":{\"City\":\"London\",\"Street\":\"Main St\"}},\"Total\":5}",
            new JsonTarget().Json(Sample()));
    }

    [Fact]
    public void ANullObjectUnderANameIsTheNullPutAndNoScopeIsBegun()
    {
        Order order = Sample();
        order.Customer!.Address = null;

        Assert.Equal("{\"Id\":1,\"Customer\":{\"Name\":\"Ada\",\"Address\":null},\"Total\":5}", new JsonTarget().Json(order));

        order.Customer = null;

        Assert.Equal("{\"Id\":1,\"Customer\":null,\"Total\":5}", new JsonTarget().Json(order));
    }

    [Fact]
    public void WithoutNestedAnObjectIsWrittenInThePlaceOfItsMemberUnderTheMembersNameInFront()
    {
        CsvTarget target = new();

        Assert.Equal("1,Ada,London,Main St,5\n", target.Lines(Sample()));
        Assert.Equal(["Id", "CustomerName", "CustomerAddressCity", "CustomerAddressStreet", "Total"], target.Names<Order>());
        Assert.Empty(target.Unwritten<Order>());
    }

    [Fact]
    public void ANullObjectInThePlaceOfItsMemberGivesEveryOfItsValuesAsMissing()
    {
        CsvTarget target = new();
        Order order = Sample();
        order.Customer = null;

        Assert.Equal("1,,,,5\n", target.Lines(order));

        order.Customer = new Customer { Name = "Ada" };

        Assert.Equal("1,Ada,,,5\n", target.Lines(order));
    }

    [Fact]
    public void FlattenedNamesGoThroughTheNameFunctionAsOne()
    {
        string json = new JsonTarget(camel: true, leaves: JsonLeaves.Nested).Json(Sample());

        Assert.Equal(
            "{\"id\":1,\"customerName\":\"Ada\",\"customerAddressCity\":\"London\",\"customerAddressStreet\":\"Main St\",\"total\":5}",
            json);
    }

    private sealed class A4
    {
        public int W { get; set; }
    }

    private sealed class A3
    {
        public int Z { get; set; }

        public A4? D { get; set; }
    }

    private sealed class A2
    {
        public int Y { get; set; }

        public A3? C { get; set; }
    }

    private sealed class A1
    {
        public int X { get; set; }

        public A2? B { get; set; }
    }

    private sealed class Top
    {
        public int Id { get; set; }

        public A1? A { get; set; }
    }

    private static Top Deep() => new()
    {
        Id = 1,
        A = new A1 { X = 2, B = new A2 { Y = 3, C = new A3 { Z = 4, D = new A4 { W = 5 } } } },
    };

    [Fact]
    public void AnObjectIsFlattenedAtMostFourObjectsDeepAndTheRestIsListed()
    {
        CsvTarget target = new();

        Assert.Equal("1,2,3,4\n", target.Lines(Deep()));
        Assert.Equal(["Id", "AX", "ABY", "ABCZ"], target.Names<Top>());
        Assert.Equal(["A3.D"], target.Unwritten<Top>());
    }

    [Fact]
    public void UnderANameThereIsNoLimit()
    {
        Assert.Equal(
            "{\"Id\":1,\"A\":{\"X\":2,\"B\":{\"Y\":3,\"C\":{\"Z\":4,\"D\":{\"W\":5}}}}}",
            new JsonTarget().Json(Deep()));
    }

    private sealed class Line
    {
        public int Id { get; set; }
    }

    private sealed class Invoice
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];

        public string? Note { get; set; }
    }

    [Fact]
    public void ACollectionUnderANameWithoutCollectionIsLeftOutAndListed()
    {
        CsvTarget target = new();
        Invoice invoice = new() { Id = 3, Lines = [new Line { Id = 1 }], Note = "x" };

        Assert.Equal("3,x\n", target.Lines(invoice));
        Assert.Equal(["Id", "Note"], target.Names<Invoice>());
        Assert.Equal(["Invoice.Lines"], target.Unwritten<Invoice>());
    }

    [Fact]
    public void ACollectionIsLeftOutOfAnObjectThatIsFlattenedToo()
    {
        CsvTarget target = new();

        Assert.Equal(["Invoice.Lines"], target.Unwritten<Holder>());
        Assert.Equal(["InvoiceId", "InvoiceNote"], target.Names<Holder>());
    }

    private sealed class Holder
    {
        public Invoice? Invoice { get; set; }
    }

    [Fact]
    public void AnObjectInsideACollectionWithoutNestedIsWrittenAsAnItem()
    {
        JsonTarget target = new(leaves: JsonLeaves.Nested);

        Assert.Equal("{\"Id\":3,\"Lines\":[{\"Id\":1},{\"Id\":2}],\"Note\":null}",
            target.Json(new Invoice { Id = 3, Lines = [new Line { Id = 1 }, new Line { Id = 2 }] }));
    }

    private sealed class Node
    {
        public int Id { get; set; }

        public Node? Next { get; set; }
    }

    private sealed class Tree
    {
        public int Id { get; set; }

        public List<Tree> Kids { get; set; } = [];
    }

    [Fact]
    public void ATypeThatContainsItselfIsWrittenByItsOwnMethod()
    {
        Node chain = new() { Id = 1, Next = new Node { Id = 2, Next = new Node { Id = 3 } } };

        Assert.Equal(
            "{\"Id\":1,\"Next\":{\"Id\":2,\"Next\":{\"Id\":3,\"Next\":null}}}",
            new JsonTarget().Json(chain));
    }

    [Fact]
    public void ATypeThatContainsItselfThroughACollectionIsWrittenToo()
    {
        Tree tree = new() { Id = 1, Kids = [new Tree { Id = 2, Kids = [new Tree { Id = 3 }] }, new Tree { Id = 4 }] };

        Assert.Equal(
            "{\"Id\":1,\"Kids\":[{\"Id\":2,\"Kids\":[{\"Id\":3,\"Kids\":[]}]},{\"Id\":4,\"Kids\":[]}]}",
            new JsonTarget().Json(tree));
    }

    [Fact]
    public void ATypeThatContainsItselfIsFlattenedAsFarAsTheLimitAndTheRestIsListed()
    {
        CsvTarget target = new();
        Node chain = new() { Id = 1, Next = new Node { Id = 2, Next = new Node { Id = 3, Next = new Node { Id = 4, Next = new Node { Id = 5 } } } } };

        Assert.Equal("1,2,3,4\n", target.Lines(chain));
        Assert.Equal(["Id", "NextId", "NextNextId", "NextNextNextId"], target.Names<Node>());
        Assert.Equal(["Node.Next"], target.Unwritten<Node>());
    }

    [Fact]
    public void AGraphWithACycleFailsAndSaysSo()
    {
        Node first = new() { Id = 1 };
        first.Next = new Node { Id = 2, Next = first };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new DictionaryTarget().Made(first));

        Assert.Contains("nested too deep", error.Message);
        Assert.Contains("cycle", error.Message);
    }

    [Fact]
    public void AFailedCompileKeepsNothingAndTheNextTryFailsTheSame()
    {
        ChosenTarget target = new("int");

        Assert.Throws<InvalidOperationException>(() => target.Text(new Parcel()));
        InvalidOperationException again = Assert.Throws<InvalidOperationException>(() => target.Text(new Parcel()));

        Assert.StartsWith("Parcel.Crate.Weight cannot be written by ChosenTarget", again.Message);
    }

    private sealed class Crate
    {
        public double Weight { get; set; }
    }

    private sealed class Parcel
    {
        public int Count { get; set; }

        public Crate? Crate { get; set; }
    }

    [Fact]
    public void ADictionaryTargetNestsObjectsAndCollections()
    {
        Dictionary<string, object?> made = (Dictionary<string, object?>)new DictionaryTarget().Made(Sample())!;
        Dictionary<string, object?> customer = (Dictionary<string, object?>)made["Customer"]!;
        Dictionary<string, object?> address = (Dictionary<string, object?>)customer["Address"]!;

        Assert.Equal(1, made["Id"]);
        Assert.Equal(5m, made["Total"]);
        Assert.Equal("Ada", customer["Name"]);
        Assert.Equal("London", address["City"]);
    }

    private struct Pair
    {
        public string? A { get; set; }

        public int B { get; set; }
    }

    private sealed class Pairs
    {
        public Pair Inner { get; set; }

        public Pair? Maybe { get; set; }
    }

    [Fact]
    public void ANullableStructIsWrittenInThePlaceOfItsMemberLikeAStruct()
    {
        CsvTarget target = new();
        Pairs pairs = new() { Inner = new Pair { A = "a", B = 2 }, Maybe = new Pair { A = "s", B = 5 } };

        Assert.Equal("a,2,s,5\n", target.Lines(pairs));
        Assert.Equal(["InnerA", "InnerB", "MaybeA", "MaybeB"], target.Names<Pairs>());
        Assert.Empty(target.Unwritten<Pairs>());
    }

    [Fact]
    public void ANullableStructWithoutAValueGivesEveryOfItsValuesAsMissing()
    {
        Assert.Equal("a,2,,\n", new CsvTarget().Lines(new Pairs { Inner = new Pair { A = "a", B = 2 } }));
    }

    [Fact]
    public void ANullableStructIsWrittenUnderItsNameWhereTheTargetHasOne()
    {
        Pairs pairs = new() { Inner = new Pair { A = "a", B = 2 }, Maybe = new Pair { A = "s", B = 5 } };

        Assert.Equal("""{"Inner":{"A":"a","B":2},"Maybe":{"A":"s","B":5}}""", new JsonTarget().Json(pairs));
    }
}
