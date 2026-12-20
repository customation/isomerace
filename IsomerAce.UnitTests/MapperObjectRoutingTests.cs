using System.Data;
using System.Data.Common;
using System.Text.Json;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;
using static IsomerAce.UnitTests.FrontKit;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// <c>Mapper&lt;T&gt;.Map&lt;object&gt;</c> and its siblings route by the class of the value, for every kind of
/// source: an object, a dictionary, a row, a reader, a registered source, a parsed element and an input.
/// </summary>
[Collection("JsonElementRegistration")]
public sealed class MapperObjectRoutingTests : IDisposable
{
    public class Shape
    {
        public string? Name { get; set; }
    }

    public sealed class Circle : Shape
    {
        public int Radius { get; set; }
    }

    public sealed class Flat
    {
        public string? Name { get; set; }

        public int Radius { get; set; }
    }

    /// <summary>A class that only a registered source can read.</summary>
    public sealed class Badge(int id, string label)
    {
        public int Id => id;

        public string Label => label;
    }

    private sealed class BadgeSource : Source<Badge>
    {
        protected override SourceValue<Badge>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Name" => Of(static badge => badge.Label, "The label"),
            "Radius" => Of(static badge => badge.Id, "The id"),
            _ => null,
        };

        public override bool PrefixedValues => false;
    }

    private sealed class LineSource : Source<string>
    {
        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Name" => Of(static line => line.Split(',')[0], "The name"),
            "Radius" => Of(static line => int.Parse(line.Split(',')[1]), "The radius"),
            _ => null,
        };
    }

    static MapperObjectRoutingTests() => Mapper.AddSource(new BadgeSource());

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MapperObjectRoutingTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Shapes (Name text, Radius integer);
            insert into Shapes values ('a', 1), ('b', 2);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private DbDataReader Reader()
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Name, Radius from Shapes order by Radius";
        return command.ExecuteReader();
    }

    private static DataTable Table()
    {
        DataTable table = new();
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Radius", typeof(int));
        table.Rows.Add("a", 1);
        table.Rows.Add("b", 2);
        return table;
    }

    // ---- Map ----------------------------------------------------------------------------------

    [Fact]
    public void AnObjectDeclaredAsObjectIsMappedAsTheClassItIs()
    {
        object circle = new Circle { Name = "round", Radius = 4 };

        Flat flat = Mapper<Flat>.Map(circle)!;

        Assert.Equal(("round", 4), (flat.Name, flat.Radius));
    }

    [Fact]
    public void AnObjectDeclaredAsABaseClassIsMappedAsTheBase()
    {
        Shape circle = new Circle { Name = "round", Radius = 4 };

        Flat flat = Mapper<Flat>.Map(circle)!;

        Assert.Equal(("round", 0), (flat.Name, flat.Radius));
        Assert.Equal(("round", 4), (Mapper<Flat>.Map<object>(circle).Name, Mapper<Flat>.Map<object>(circle).Radius));
    }

    [Fact]
    public void ANullDeclaredAsObjectGivesTheDefault()
    {
        Assert.Null(Mapper<Flat>.Map<object>(null!));
        Assert.Equal(0, Mapper<int>.Map<object>(null!));
    }

    [Fact]
    public void ADictionaryDeclaredAsObjectIsMappedAsADictionary()
    {
        object values = new Dictionary<string, object?> { ["Name"] = "d", ["Radius"] = "7" };

        Flat flat = Mapper<Flat>.Map(values)!;

        Assert.Equal(("d", 7), (flat.Name, flat.Radius));
    }

    [Fact]
    public void ARowDeclaredAsObjectIsMappedByItsColumns()
    {
        object row = Table().Rows[1];

        Flat flat = Mapper<Flat>.Map(row)!;

        Assert.Equal(("b", 2), (flat.Name, flat.Radius));
    }

    [Fact]
    public void AReaderDeclaredAsObjectIsMappedFromTheRowItIsOn()
    {
        using DbDataReader reader = Reader();
        reader.Read();
        object declared = reader;

        Flat flat = Mapper<Flat>.Map(declared)!;

        Assert.Equal(("a", 1), (flat.Name, flat.Radius));
    }

    [Fact]
    public void ARecordDeclaredAsObjectIsMappedByItsFields()
    {
        using DbDataReader reader = Reader();
        reader.Read();
        reader.Read();
        object declared = (IDataRecord)reader;

        Flat flat = Mapper<Flat>.Map(declared)!;

        Assert.Equal(("b", 2), (flat.Name, flat.Radius));
    }

    [Fact]
    public void ARegisteredSourcesItemDeclaredAsObjectIsReadThroughItsSource()
    {
        object badge = new Badge(9, "nine");

        Flat flat = Mapper<Flat>.Map(badge)!;

        Assert.Equal(("nine", 9), (flat.Name, flat.Radius));
    }

    [Fact]
    public void AParsedElementDeclaredAsObjectIsReadAsJson()
    {
        object element = JsonDocument.Parse("""{"name":"j","radius":5}""").RootElement;

        Flat flat = Mapper<Flat>.Map(element)!;

        Assert.Equal(("j", 5), (flat.Name, flat.Radius));
    }

    [Fact]
    public void AnInputDeclaredAsObjectIsReadAsTheInputItIs()
    {
        object json = Json.From("""{"name":"j","radius":5}""");
        object item = new LineSource().Item("i,6");

        Assert.Equal(("j", 5), (Mapper<Flat>.Map(json)!.Name, Mapper<Flat>.Map(json)!.Radius));
        Assert.Equal(("i", 6), (Mapper<Flat>.Map(item)!.Name, Mapper<Flat>.Map(item)!.Radius));
    }

    [Fact]
    public void ACsvInputDeclaredAsObjectGivesTheFirstRow()
    {
        string path = TempFile("Name,Radius\nc,3\nd,4\n");

        try
        {
            object input = Csv.File(path);

            Assert.Equal(("c", 3), (Mapper<Flat>.Map(input)!.Name, Mapper<Flat>.Map(input)!.Radius));
            Assert.True(IsClosed(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AValueTypeDeclaredAsObjectIsMappedAsTheTypeItIs()
    {
        Assert.Equal(5, Mapper<long>.Map<object>(5));
        Assert.Equal("5", Mapper<string>.Map<object>(5));
        Assert.Equal((1, 2), Mapper<(int, int)>.Map<object>((1, 2)));
    }

    [Fact]
    public void AListDeclaredAsObjectIsOneItemToMapAndRefused()
    {
        object list = new List<Circle> { new() { Name = "a" } };

        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.Map(list));
    }

    [Fact]
    public void ATableDeclaredAsObjectIsManyItemsToMapAndRefused()
        => Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.Map((object)Table()));

    [Fact]
    public void AnObjectDeclaredAsObjectIsFilledAsTheClassItIs()
    {
        object circle = new Circle { Name = "round", Radius = 4 };
        Flat target = new() { Name = "old" };

        Flat result = Mapper<Flat>.Map(circle, target);

        Assert.Same(target, result);
        Assert.Equal(("round", 4), (target.Name, target.Radius));
    }

    [Fact]
    public void ARowDeclaredAsObjectFillsAnObject()
    {
        Flat target = new() { Name = "old", Radius = 99 };

        Mapper<Flat>.Map((object)Table().Rows[0], target);

        Assert.Equal(("a", 1), (target.Name, target.Radius));
    }

    // ---- MapAll and the rest ------------------------------------------------------------------

    [Fact]
    public void AListDeclaredAsObjectIsMappedElementByElementAsItsClasses()
    {
        object list = new List<Circle> { new() { Name = "a", Radius = 1 }, new() { Name = "b", Radius = 2 } };

        Assert.Equal([("a", 1), ("b", 2)], Mapper<Flat>.MapAll(list).Select(flat => (flat.Name, flat.Radius)));
    }

    [Fact]
    public void ATableAReaderAndRowsDeclaredAsObjectAreMappedAsManyItems()
    {
        Assert.Equal(2, Mapper<Flat>.MapAll((object)Table()).Count);
        Assert.Equal(2, Mapper<Flat>.MapAll((object)Table().Rows).Count);

        using DbDataReader reader = Reader();
        Assert.Equal(2, Mapper<Flat>.MapAll((object)reader).Count);
    }

    [Fact]
    public void AnInputDeclaredAsObjectIsMappedAsManyItems()
    {
        object json = Json.From("""[{"name":"j","radius":5},{"name":"k","radius":6}]""");
        object lines = new LineSource().Items(["x,1", "y,2"]);

        Assert.Equal([5, 6], Mapper<Flat>.MapAll(json).Select(flat => flat.Radius));
        Assert.Equal([1, 2], Mapper<Flat>.MapAll(lines).Select(flat => flat.Radius));
    }

    [Fact]
    public void AnObjectIsOneItemToMapAllAndRefused()
        => Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.MapAll((object)new Circle()));

    [Fact]
    public async Task AReaderAndAnInputDeclaredAsObjectAreMappedAsynchronously()
    {
        using DbDataReader reader = Reader();

        Assert.Equal(2, (await Mapper<Flat>.MapAllAsync((object)reader)).Count);
        Assert.Equal([5, 6], (await Mapper<Flat>.MapAllAsync((object)Json.From("""[{"radius":5},{"radius":6}]"""))).Select(flat => flat.Radius));
    }

    [Fact]
    public void AnythingDeclaredAsObjectIsStreamedAsTheClassItIs()
    {
        Assert.Equal([1, 2], Mapper<Flat>.Stream((object)new List<Circle> { new() { Radius = 1 }, new() { Radius = 2 } }).Select(flat => flat.Radius));
        Assert.Equal([5, 6], Mapper<Flat>.Stream((object)Json.From("""[{"radius":5},{"radius":6}]""")).Select(flat => flat.Radius));

        using DbDataReader reader = Reader();
        Assert.Equal([1, 2], Mapper<Flat>.Stream((object)reader).Select(flat => flat.Radius));
    }

    [Fact]
    public async Task AnythingDeclaredAsObjectIsStreamedAsynchronouslyAsTheClassItIs()
    {
        Assert.Equal([1, 2], (await Collect(Mapper<Flat>.StreamAsync((object)new List<Circle> { new() { Radius = 1 }, new() { Radius = 2 } }))).Select(flat => flat.Radius));
        Assert.Equal([5, 6], (await Collect(Mapper<Flat>.StreamAsync((object)Json.From("""[{"radius":5},{"radius":6}]""")))).Select(flat => flat.Radius));
        Assert.Equal([1, 2], (await Collect(Mapper<Flat>.StreamAsync((object)Async(new[] { new Circle { Radius = 1 }, new Circle { Radius = 2 } })))).Select(flat => flat.Radius));
    }

    [Fact]
    public void ACallThatCarriesAValueRoutesByTheClassToo()
    {
        object circle = new Circle { Name = "round", Radius = 4 };

        Assert.Equal(4, Mapper<Flat>.With("context").Map(circle)!.Radius);
        Assert.Equal([4], Mapper<Flat>.With("context").MapAll((object)new List<Circle> { new() { Radius = 4 } }).Select(flat => flat.Radius));
    }
}
