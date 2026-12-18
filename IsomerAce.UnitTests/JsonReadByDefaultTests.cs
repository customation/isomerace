using System.Net;
using System.Reflection;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

/// <summary>
/// A <see cref="JsonElement"/> is read as JSON by the mapper without anyone
/// registering a source. These tests register for <see cref="JsonElement"/>,
/// which is for the whole process: they run one at a time, and put back what
/// the engine registers by itself.
/// </summary>
[Collection("JsonElementRegistration")]
public sealed class JsonReadByDefaultTests
{
    public sealed class Place
    {
        public string? City { get; set; }

        public int Zip { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public Place? Where { get; set; }

        public List<string> Tags { get; set; } = [];
    }

    public sealed class Counted
    {
        public int Id { get; set; }

        public string? Customer { get; set; }
    }

    public sealed class Counted2
    {
        public int Id { get; set; }

        public string? Customer { get; set; }
    }

    public sealed class Envelope
    {
        public int Number { get; set; }

        public JsonElement Payload { get; set; }
    }

    public sealed class Letter
    {
        public int Number { get; set; }

        public Place? Payload { get; set; }
    }

    public sealed class Box
    {
        public JsonElement[] Elements { get; set; } = [];
    }

    public sealed class Crate
    {
        public List<Place> Elements { get; set; } = [];
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>A source that reads every element as an order whose id is the number of properties, to tell it from the library's.</summary>
    private sealed class CountingSource : Source<JsonElement>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<JsonElement>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Id" => Of(static element => element.ValueKind == JsonValueKind.Object ? element.EnumerateObject().Count() : -1, "Count"),
            "Customer" => Of(static _ => "counted", "Customer"),
            _ => null,
        };
    }

    [Fact]
    public void MapReadsAnElementAsJsonWithoutARegistration()
    {
        Order order = Mapper<Order>.Map(Parse("""{"id":7,"customer":"Ada","where":{"city":"Oslo","zip":150},"tags":["a","b"]}"""))!;

        Assert.Equal(7, order.Id);
        Assert.Equal("Ada", order.Customer);
        Assert.Equal("Oslo", order.Where!.City);
        Assert.Equal(150, order.Where.Zip);
        Assert.Equal(["a", "b"], order.Tags);
    }

    [Fact]
    public void MapAllReadsAListOfElementsAsJson()
    {
        List<Order> orders = Mapper<Order>.MapAll(new List<JsonElement> { Parse("""{"id":1}"""), Parse("""{"id":2,"customer":"B"}""") });

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal("B", orders[1].Customer);
    }

    [Fact]
    public void MapFillsAnExistingObjectFromAnElement()
    {
        Order order = Mapper<Order>.Map(Parse("""{"id":9}"""), new Order { Customer = "kept" });

        Assert.Equal(9, order.Id);
        Assert.Equal("kept", order.Customer);
    }

    [Fact]
    public void ThePairOfAnElementAndAClassReadsJson()
    {
        Order order = Mapper<JsonElement, Order>.Map(Parse("""{"id":5,"customer":"C"}"""))!;

        Assert.Equal(5, order.Id);
        Assert.Equal("C", order.Customer);
    }

    [Fact]
    public void AJsonElementMemberOfAnObjectBecomesAnObjectMember()
    {
        Letter letter = Mapper<Letter>.Map(new Envelope { Number = 3, Payload = Parse("""{"city":"Rome","zip":100}""") })!;

        Assert.Equal(3, letter.Number);
        Assert.Equal("Rome", letter.Payload!.City);
        Assert.Equal(100, letter.Payload.Zip);
    }

    [Fact]
    public void AnArrayOfElementsInAnObjectBecomesAListOfObjects()
    {
        Crate crate = Mapper<Crate>.Map(new Box { Elements = [Parse("""{"city":"A"}"""), Parse("""{"city":"B","zip":2}""")] })!;

        Assert.Equal(["A", "B"], crate.Elements.Select(place => place.City));
        Assert.Equal(2, crate.Elements[1].Zip);
    }

    [Fact]
    public void ASourceRegisteredByTheUserWinsOverTheDefault()
    {
        try
        {
            MapperSources.Add(new CountingSource());

            // A method compiled before keeps the source it was made with, so this is a type nothing else maps.
            Counted counted = Mapper<Counted>.Map(Parse("""{"id":7,"customer":"Ada","other":1}"""))!;

            Assert.Equal(3, counted.Id);
            Assert.Equal("counted", counted.Customer);
        }
        finally
        {
            MapperSources.Add(JsonSource.Default);
        }

        Assert.Equal("Ada", Mapper<Counted2>.Map(Parse("""{"id":7,"customer":"Ada"}"""))!.Customer);
    }

    [Fact]
    public void TheDefaultSourceIsTheOneRegisteredWithTheMapperToo()
    {
        MapperSources.Add(JsonSource.Default);

        Order order = Mapper<Order>.Map(Parse("""{"id":4}"""))!;

        Assert.Equal(4, order.Id);
    }

    [Fact]
    public void AnElementThatIsNotAnObjectIsReadAsASingleValue()
    {
        Assert.Equal(5, Mapper<int>.Map(Parse("5")));
        Assert.Equal("x", Mapper<string>.Map(Parse("\"x\"")));
    }

    [Fact]
    public void AnObjectThatHoldsNoJsonIsNotAffected()
    {
        Letter letter = Mapper<Letter>.Map(new Order { Id = 4, Where = new Place { City = "X" } })!;

        Assert.Equal(0, letter.Number);
        Assert.Null(letter.Payload);
    }

    /// <summary>
    /// A second copy of the library, loaded from its bytes, has a registry of its own in which nothing is
    /// registered, however the tests that share this process have registered in the first. What it does with
    /// an element is what the library does when nothing has been registered.
    /// </summary>
    [Fact]
    public void AnElementIsReadAsJsonByALibraryNothingIsRegisteredIn()
    {
        byte[] bytes = File.ReadAllBytes(typeof(JsonSource).Assembly.Location);
        JsonElement element = Parse("""{"name":"n","value":"v","comment":"c","secure":true}""");

#if NET
        System.Runtime.Loader.AssemblyLoadContext context = new("library-without-registrations", isCollectible: true);

        try
        {
            Cookie cookie = MapWith(context.LoadFromStream(new MemoryStream(bytes)), element);

            Assert.Equal("n", cookie.Name);
            Assert.Equal("v", cookie.Value);
            Assert.Equal("c", cookie.Comment);
            Assert.True(cookie.Secure);
        }
        finally
        {
            context.Unload();
        }
#else
        Cookie cookie = MapWith(Assembly.Load(bytes), element);

        Assert.Equal("n", cookie.Name);
        Assert.Equal("v", cookie.Value);
        Assert.Equal("c", cookie.Comment);
        Assert.True(cookie.Secure);
#endif
    }

    private static Cookie MapWith(Assembly library, JsonElement element)
    {
        Assert.NotSame(typeof(Mapper<>).Assembly, library);

        Type mapper = library.GetType("IsomerAce.Mapper`1", throwOnError: true)!.MakeGenericType(typeof(Cookie));
        MethodInfo map = mapper.GetMethods()
            .Single(method => method.Name == "Map" && method.IsGenericMethodDefinition && method.GetParameters().Length == 1)
            .MakeGenericMethod(typeof(JsonElement));

        return (Cookie)map.Invoke(null, [element])!;
    }
}
