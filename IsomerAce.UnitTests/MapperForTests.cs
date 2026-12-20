using System.Data;
using System.Data.Common;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace IsomerAce.UnitTests;

/// <summary><c>Mapper&lt;T&gt;.For&lt;TSource&gt;</c>: the compiled method, with and without a sample.</summary>
public sealed class MapperForTests : IDisposable
{
    public class Shape
    {
        public string? Name { get; set; }
    }

    public sealed class Circle : Shape
    {
        public int Radius { get; set; }
    }

    public sealed class Square : Shape
    {
        public int Side { get; set; }
    }

    public sealed class Flat
    {
        public string? Name { get; set; }

        public int Radius { get; set; }

        public int Side { get; set; }
    }

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public MapperForTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Shapes (Name text, Radius integer);
            create table Boxes (Name text, Side integer);
            insert into Shapes values ('a', 1), ('b', 2);
            insert into Boxes values ('c', 3);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private DbDataReader Reader(string sql)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    [Fact]
    public void WithoutASampleItIsTheMethodOfThePair()
    {
        Func<Circle, Flat> map = Mapper<Flat>.For<Circle>();

        Flat flat = map(new Circle { Name = "c", Radius = 5 });

        Assert.Equal(("c", 5), (flat.Name, flat.Radius));
        Assert.Same(map, Mapper<Flat>.For<Circle>());
    }

    [Fact]
    public void ASampleOfTheDeclaredClassGivesTheMethodOfThePair()
    {
        Func<Circle, Flat> bySample = Mapper<Flat>.For(new Circle());

        Assert.Same(Mapper<Flat>.For<Circle>(), bySample);
    }

    [Fact]
    public void ASampleDeclaredAsABaseClassGivesTheMethodOfThePairAsMapMapsIt()
    {
        Shape circle = new Circle { Name = "c", Radius = 5 };

        Func<Shape, Flat> map = Mapper<Flat>.For(circle);

        Assert.Same(Mapper<Flat>.For<Shape>(), map);
        Assert.Equal(("c", 0), (map(circle).Name, map(circle).Radius));
        Assert.Equal((Mapper<Flat>.Map(circle).Name, Mapper<Flat>.Map(circle).Radius), (map(circle).Name, map(circle).Radius));
    }

    [Fact]
    public void ASampleCastToObjectBindsToTheClassTheSampleHas()
    {
        Shape circle = new Circle { Name = "c", Radius = 5 };

        Func<object, Flat> map = Mapper<Flat>.For((object)circle);

        Assert.Equal(("c", 5), (map(circle).Name, map(circle).Radius));
    }

    public class Part
    {
        public string? Sku { get; set; }
    }

    public sealed class Gear : Part
    {
        public int Teeth { get; set; }
    }

    public class PartDto
    {
        public string? Sku { get; set; }
    }

    public sealed class GearDto : PartDto
    {
        public int Teeth { get; set; }
    }

    [Fact]
    public void ASampleDeclaredAsABaseClassTakesTheDerivedPairsOfItsPairAsMapDoes()
    {
        Mapper<Part, PartDto>.Configure(c => c.Derived<Gear, GearDto>());
        Part sample = new Gear { Sku = "g", Teeth = 12 };

        PartDto bySample = Mapper<PartDto>.For(sample)(sample);
        PartDto byMap = Mapper<PartDto>.Map(sample);

        Assert.IsType<GearDto>(byMap);
        Assert.IsType<GearDto>(bySample);
        Assert.Equal(12, ((GearDto)bySample).Teeth);
    }

    [Fact]
    public void WithoutASampleABaseClassIsMappedAsTheBase()
    {
        Func<Shape, Flat> map = Mapper<Flat>.For<Shape>();

        Flat flat = map(new Circle { Name = "c", Radius = 5 });

        Assert.Equal(("c", 0), (flat.Name, flat.Radius));
    }

    [Fact]
    public void ASampleDeclaredAsObjectBindsToTheClassTheSampleHas()
    {
        Func<object, Flat> map = Mapper<Flat>.For<object>(new Square { Name = "s", Side = 7 });

        Flat flat = map(new Square { Name = "t", Side = 8 });

        Assert.Equal(("t", 8), (flat.Name, flat.Side));
    }

    [Fact]
    public void ANullSampleDeclaredAsObjectGivesAMethodThatRoutesByTheClassOfEachValue()
    {
        Func<object, Flat> map = Mapper<Flat>.For<object>();

        Assert.Equal(5, map(new Circle { Radius = 5 }).Radius);
        Assert.Equal(7, map(new Square { Side = 7 }).Side);
        Assert.Null(map(null!));
    }

    [Fact]
    public void ASampleThatIsAReaderGivesTheMethodOfItsResult()
    {
        using DbDataReader reader = Reader("select Name, Radius from Shapes order by Radius");
        Func<DbDataReader, Flat> map = Mapper<Flat>.For(reader);

        List<Flat> all = [];

        while (reader.Read())
        {
            all.Add(map(reader));
        }

        Assert.Equal([1, 2], all.Select(flat => flat.Radius));
    }

    [Fact]
    public void WithoutASampleAReaderIsLookedUpOnEachCallAndAnyResultWorks()
    {
        Func<DbDataReader, Flat> map = Mapper<Flat>.For<DbDataReader>();

        using (DbDataReader shapes = Reader("select Name, Radius from Shapes where Radius = 2"))
        {
            shapes.Read();
            Assert.Equal(2, map(shapes).Radius);
        }

        using DbDataReader boxes = Reader("select Name, Side from Boxes");
        boxes.Read();
        Assert.Equal(3, map(boxes).Side);
    }

    [Fact]
    public void ASampleThatIsARowGivesTheMethodOfItsTable()
    {
        DataTable table = new();
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Radius", typeof(int));
        table.Rows.Add("a", 1);
        table.Rows.Add("b", 2);

        Func<DataRow, Flat> map = Mapper<Flat>.For(table.Rows[0]);

        Assert.Equal([1, 2], table.Rows.Cast<DataRow>().Select(row => map(row).Radius));
    }

    [Fact]
    public void ATableIsMappedWithMapAllAndHasNoMethodOfItsOwn()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.For(new DataTable()));

        // Without a sample there is a method, which says what to call instead when it is called.
        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.For<DataTable>()(new DataTable()));
    }

    [Fact]
    public void AListHasAMethodThatSaysWhatToCallInstead()
    {
        Func<List<Circle>, Flat> map = Mapper<Flat>.For<List<Circle>>();

        Assert.Throws<InvalidOperationException>(() => map([new Circle()]));
    }

    [Fact]
    public void TheMethodOfAPairHoldsItsConfiguration()
    {
        Mapper<ConfiguredFrom, ConfiguredTo>.Configure(map => map.Set(to => to.Label, from => from.Text.ToUpperInvariant()));

        Func<ConfiguredFrom, ConfiguredTo> map = Mapper<ConfiguredTo>.For<ConfiguredFrom>();

        Assert.Equal("ABC", map(new ConfiguredFrom { Text = "abc" }).Label);
    }

    public sealed class ConfiguredFrom
    {
        public string Text { get; set; } = "";
    }

    public sealed class ConfiguredTo
    {
        public string? Label { get; set; }
    }
}
