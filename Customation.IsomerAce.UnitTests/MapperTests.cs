using System.Data;
using System.Data.Common;
using System.Text.Json;
using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace Customation.IsomerAce.UnitTests;

public class MapperTests : IDisposable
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

    private class Line
    {
        public string? Product { get; set; }
        public int Quantity { get; set; }
        public decimal Price { get; set; }
    }

    private class LineDto
    {
        public string? Product { get; set; }
        public long Quantity { get; set; }
        public decimal Price { get; set; }
    }

    private class Order
    {
        public int Id { get; set; }
        public Customer? Customer { get; set; }
        public List<Line>? Lines { get; set; }
        public int[] Tags = [];
        public Level Level { get; set; }
        public Level SecondLevel { get; set; }
        public int? Discount { get; set; }
        public string? Total { get; set; }
        public Address? ShipTo { get; set; }
    }

    private class OrderDto
    {
        public long Id { get; set; }
        public int CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerAddressCity { get; set; }
        public LineDto[]? Lines { get; set; }
        public HashSet<long>? Tags { get; set; }
        public LevelDto Level { get; set; }
        public string? SecondLevel { get; set; }
        public int Discount { get; set; } = -1;
        public decimal Total { get; set; }
        public AddressDto? ShipTo { get; set; }
    }

    private record OrderSummary(long Id, string? CustomerName, decimal Total);

    private struct Point
    {
        public int X { get; set; }
        public int Y;
    }

    private class PointDto
    {
        public long X { get; set; }
        public long Y { get; set; }
    }

    private class SourceA
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private class SourceB
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Extra { get; set; }
    }

    private class Flat
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private class ConfigSource
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Secret { get; set; }
    }

    private class ConfigTarget
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string Secret { get; set; } = "target secret";
        public string? Label { get; set; }
    }

    private class Item
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public double Weight { get; set; }
    }

    private record ItemRecord(int Id, string? Name, double Weight);

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly List<SqliteCommand> _commands = [];

    static MapperTests()
    {
        Mapper<ConfigSource, ConfigTarget>.Configure(map => map
            .Ignore(target => target.Secret)
            .Set(target => target.Label, source => $"#{source.Id}"));
    }

    public MapperTests()
    {
        _connection.Open();
        Execute("create table Item (Id integer primary key, Name text, Weight real)");
        Execute("insert into Item values (1, 'Anvil', 22.5), (2, null, 0), (3, 'Hammer', 1.25)");
    }

    public void Dispose()
    {
        _commands.ForEach(command => command.Dispose());
        _connection.Dispose();
    }

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private SqliteDataReader Read(string sql)
    {
        // Disposing the command would close its reader; they go together at the end.
        SqliteCommand command = _connection.CreateCommand();
        _commands.Add(command);
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private const string ItemSql = "select Id, Name, Weight from Item order by Id";

    private static string Text(object? value) => JsonSerializer.Serialize(value, Json);

    /// <summary>The result as text, or the type of the exception, so two ways of mapping can be compared whatever they do.</summary>
    private static string Outcome(Func<object?> map)
    {
        try
        {
            return "ok " + Text(map());
        }
        catch (Exception exception)
        {
            return "throws " + exception.GetType().Name;
        }
    }

    private static DataTable ItemTable()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Weight", typeof(double));
        table.Rows.Add(1, "Anvil", 22.5);
        table.Rows.Add(2, DBNull.Value, 0.0);
        table.Rows.Add(3, "Hammer", 1.25);
        return table;
    }

    private static List<Item> ExpectedItems() =>
    [
        new Item { Id = 1, Name = "Anvil", Weight = 22.5 },
        new Item { Id = 2, Name = null, Weight = 0 },
        new Item { Id = 3, Name = "Hammer", Weight = 1.25 },
    ];

    private static Order SampleOrder() => new()
    {
        Id = 7,
        Customer = new Customer { Id = 3, Name = "Ada", Address = new Address { Street = "1 Main St", City = "Oslo" } },
        Lines =
        [
            new Line { Product = "Anvil", Quantity = 2, Price = 149.90m },
            new Line { Product = "Hammer", Quantity = 1, Price = 19.50m },
        ],
        Tags = [1, 2, 2],
        Level = Level.High,
        SecondLevel = Level.Low,
        Discount = 5,
        Total = "319.30",
        ShipTo = new Address { Street = "2 Side St", City = "Bergen" },
    };

    private static IEnumerable<SourceA> LazySources()
    {
        yield return new SourceA { Id = 1, Name = "one" };
        yield return new SourceA { Id = 2, Name = "two" };
        yield return new SourceA { Id = 3, Name = "three" };
    }

    // 1. Object to object

    [Fact]
    public void AFlatClassMapsTheSameInferredAndTyped()
    {
        SourceA source = new() { Id = 4, Name = "Ada" };

        Flat inferred = Mapper<Flat>.Map(source);

        Assert.Equal(Text(Mapper<SourceA, Flat>.Map(source)), Text(inferred));
        Assert.Equal((4, "Ada"), (inferred.Id, inferred.Name));
    }

    [Fact]
    public void NestedObjectsAndConversionsMapTheSameInferredAndTyped()
    {
        Order order = SampleOrder();

        OrderDto inferred = Mapper<OrderDto>.Map(order);

        Assert.Equal(Text(Mapper<Order, OrderDto>.Map(order)), Text(inferred));
        Assert.Equal(7, inferred.Id);
        Assert.Equal(LevelDto.High, inferred.Level);
        Assert.Equal("Low", inferred.SecondLevel);
        Assert.Equal(319.30m, inferred.Total);
        Assert.Equal(5, inferred.Discount);
        Assert.Equal("Bergen", inferred.ShipTo!.City);
    }

    [Fact]
    public void FlatteningTakesNamesFromThePath()
    {
        Order order = SampleOrder();

        OrderDto result = Mapper<OrderDto>.Map(order);

        Assert.Equal("Ada", result.CustomerName);
        Assert.Equal("Oslo", result.CustomerAddressCity);
        Assert.Equal(3, result.CustomerId);
    }

    [Fact]
    public void CollectionsOfObjectsMapElementByElement()
    {
        Order order = SampleOrder();

        OrderDto result = Mapper<OrderDto>.Map(order);

        Assert.Equal(["Anvil", "Hammer"], result.Lines!.Select(line => line.Product));
        Assert.Equal([2L, 1L], result.Lines!.Select(line => line.Quantity));
        Assert.Equal([149.90m, 19.50m], result.Lines!.Select(line => line.Price));
        Assert.Equal(new HashSet<long> { 1, 2 }, result.Tags);
    }

    [Fact]
    public void ARecordTargetIsBuiltThroughItsConstructor()
    {
        Order order = SampleOrder();

        OrderSummary inferred = Mapper<OrderSummary>.Map(order);

        Assert.Equal(Text(Mapper<Order, OrderSummary>.Map(order)), Text(inferred));
        Assert.Equal(new OrderSummary(7, "Ada", 319.30m), inferred);
    }

    [Fact]
    public void AStructSourceMapsTheSameInferredAndTyped()
    {
        Point point = new() { X = 3, Y = 4 };

        PointDto inferred = Mapper<PointDto>.Map(point);

        Assert.Equal(Text(Mapper<Point, PointDto>.Map(point)), Text(inferred));
        Assert.Equal((3L, 4L), (inferred.X, inferred.Y));
    }

    [Fact]
    public void EnumsNumbersAndStringsConvert()
    {
        Order order = SampleOrder();

        OrderDto result = Mapper<OrderDto>.Map(order);

        Assert.Equal(LevelDto.High, result.Level);
        Assert.Equal("Low", result.SecondLevel);
        Assert.Equal(319.30m, result.Total);
        Assert.Equal(7L, result.Id);
    }

    // 2. Configured pairs

    [Fact]
    public void AConfiguredPairIsHonouredByTheInferredForm()
    {
        ConfigSource source = new() { Id = 9, Name = "Ada", Secret = "source secret" };

        ConfigTarget inferred = Mapper<ConfigTarget>.Map(source);

        Assert.Equal(Text(Mapper<ConfigSource, ConfigTarget>.Map(source)), Text(inferred));
        Assert.Equal("#9", inferred.Label);
        Assert.Equal("target secret", inferred.Secret);
        Assert.Equal("Ada", inferred.Name);
    }

    [Fact]
    public void AConfiguredPairIsHonouredForObjectsDeclaredAsObject()
    {
        object source = new ConfigSource { Id = 9, Name = "Ada", Secret = "source secret" };

        ConfigTarget result = Mapper<ConfigTarget>.Map(source);

        Assert.Equal("#9", result.Label);
        Assert.Equal("target secret", result.Secret);
    }

    [Fact]
    public void AConfiguredPairIsHonouredInMapAllAndFor()
    {
        List<ConfigSource> sources = [new() { Id = 1, Secret = "a" }, new() { Id = 2, Secret = "b" }];

        List<ConfigTarget> all = Mapper<ConfigTarget>.MapAll(sources);
        ConfigTarget one = Mapper<ConfigTarget>.For(sources[0])(sources[1]);

        Assert.Equal(["#1", "#2"], all.Select(target => target.Label));
        Assert.Equal(["target secret", "target secret"], all.Select(target => target.Secret));
        Assert.Equal("#2", one.Label);
    }

    // 3. Source declared as object

    [Fact]
    public void AClassInstanceDeclaredAsObjectMapsAsItsOwnType()
    {
        SourceA typed = new() { Id = 4, Name = "Ada" };
        object untyped = typed;

        Flat fromObject = Mapper<Flat>.Map(untyped);

        Assert.Equal(Text(Mapper<Flat>.Map(typed)), Text(fromObject));
        Assert.Equal(Text(Mapper<SourceA, Flat>.Map(typed)), Text(fromObject));
        Assert.Equal((4, "Ada"), (fromObject.Id, fromObject.Name));
    }

    [Fact]
    public void AnAnonymousTypeDeclaredAsObjectMaps()
    {
        object source = new { Id = 3, Name = "Ada" };

        Flat result = Mapper<Flat>.Map(source);

        Assert.Equal((3, "Ada"), (result.Id, result.Name));
    }

    [Fact]
    public void ADictionaryDeclaredAsObjectMaps()
    {
        object source = new Dictionary<string, object?> { ["Id"] = 5, ["Name"] = "Ada" };

        Flat result = Mapper<Flat>.Map(source);

        Assert.Equal((5, "Ada"), (result.Id, result.Name));
    }

    [Fact]
    public void ADataRowDeclaredAsObjectMaps()
    {
        DataTable table = ItemTable();
        object row = table.Rows[0];

        Item result = Mapper<Item>.Map(row);

        Assert.Equal(Text(Mapper<Item>.Map(table.Rows[0])), Text(result));
        Assert.Equal((1, "Anvil", 22.5), (result.Id, result.Name, result.Weight));
    }

    [Fact]
    public void AListDeclaredAsObjectMapsAllItsElements()
    {
        List<SourceA> sources = [new() { Id = 1, Name = "one" }, new() { Id = 2, Name = "two" }];
        object untyped = sources;

        List<Flat> result = Mapper<Flat>.MapAll(untyped);

        Assert.Equal(Text(Mapper<SourceA, Flat>.MapAll(sources)), Text(result));
        Assert.Equal([1, 2], result.Select(flat => flat.Id));
        Assert.Equal(["one", "two"], result.Select(flat => flat.Name));
    }

    [Fact]
    public void ANullDeclaredAsObjectGivesTheDefault()
    {
        object? none = null;

        Assert.Null(Mapper<Flat>.Map(none));
        Assert.Equal(0, Mapper<int>.Map(none));
        Assert.Null(Mapper<PointDto>.Map(none));
    }

    // 4. Typed null

    [Fact]
    public void ATypedNullMapsTheSameInferredAndTyped()
    {
        SourceA? none = null;

        string inferred = Outcome(() => Mapper<Flat>.Map(none));
        string typed = Outcome(() => Mapper<SourceA, Flat>.Map(none!));

        Assert.Equal(typed, inferred);
    }

    // 5. Dictionaries

    [Fact]
    public void ADictionaryWithObjectValuesMapsTheSameInferredAndTyped()
    {
        Dictionary<string, object?> source = new() { ["Id"] = 5, ["Name"] = "Ada", ["Weight"] = 1.5 };

        Item inferred = Mapper<Item>.Map(source);

        Assert.Equal(Text(Mapper<Dictionary<string, object?>, Item>.Map(source)), Text(inferred));
        Assert.Equal((5, "Ada", 1.5), (inferred.Id, inferred.Name, inferred.Weight));
    }

    [Fact]
    public void ADictionaryWithMissingKeysAndNullValuesMaps()
    {
        Dictionary<string, object?> source = new() { ["Id"] = 5, ["Name"] = null };

        Item inferred = Mapper<Item>.Map(source);

        Assert.Equal(Text(Mapper<Dictionary<string, object?>, Item>.Map(source)), Text(inferred));
        Assert.Equal(5, inferred.Id);
        Assert.Null(inferred.Name);
        Assert.Equal(0.0, inferred.Weight);
    }

    [Fact]
    public void ADictionaryWithTextValuesMapsTheSameInferredAndTyped()
    {
        Dictionary<string, string> source = new() { ["Id"] = "5", ["Name"] = "Ada", ["Weight"] = "2.5" };

        Item inferred = Mapper<Item>.Map(source);

        Assert.Equal(Text(Mapper<Dictionary<string, string>, Item>.Map(source)), Text(inferred));
        Assert.Equal((5, "Ada", 2.5), (inferred.Id, inferred.Name, inferred.Weight));
    }

    // 6. Rows and tables

    [Fact]
    public void ADataRowMapsByItsTablesColumns()
    {
        DataTable table = ItemTable();

        List<Item> items = [];
        foreach (DataRow row in table.Rows)
        {
            items.Add(Mapper<Item>.Map(row));
        }

        Assert.Equal(Text(ExpectedItems()), Text(items));
    }

    [Fact]
    public void ADataTableGivesOnePerRow()
    {
        DataTable table = ItemTable();

        List<Item> items = Mapper<Item>.MapAll(table);

        Assert.Equal(Text(ExpectedItems()), Text(items));
        Assert.Equal([1, 2, 3], items.Select(item => item.Id));
    }

    [Fact]
    public void ADataTableCannotBeMappedToOneItem()
    {
        DataTable table = ItemTable();

        Assert.Throws<InvalidOperationException>(() => Mapper<Item>.Map(table));
    }

    [Fact]
    public void TheRowsOfATableAsAnEnumerableMapOnePerRow()
    {
        DataTable table = ItemTable();

        List<Item> fromRows = Mapper<Item>.MapAll(table.AsEnumerable());

        Assert.Equal(Text(Mapper<Item>.MapAll(table)), Text(fromRows));
        Assert.Equal(Text(ExpectedItems()), Text(fromRows));
    }

    [Fact]
    public void AnEmptyDataTableGivesAnEmptyList()
    {
        DataTable table = ItemTable();
        table.Rows.Clear();

        Assert.Empty(Mapper<Item>.MapAll(table));
    }

    // 7. Readers

    [Fact]
    public void ASqliteReaderMapsAllRowsWhateverItIsDeclaredAs()
    {
        using SqliteDataReader sqlite = Read(ItemSql);
        using SqliteDataReader forDb = Read(ItemSql);
        using SqliteDataReader forInterface = Read(ItemSql);

        DbDataReader db = forDb;
        IDataReader plain = forInterface;

        string expected = Text(ExpectedItems());

        Assert.Equal(expected, Text(Mapper<Item>.MapAll(sqlite)));
        Assert.Equal(expected, Text(Mapper<Item>.MapAll(db)));
        Assert.Equal(expected, Text(Mapper<Item>.MapAll(plain)));
    }

    [Fact]
    public void MapAllGivesTheRemainingRowsOfAReader()
    {
        using SqliteDataReader reader = Read(ItemSql);
        Assert.True(reader.Read());

        List<Item> rest = Mapper<Item>.MapAll(reader);

        Assert.Equal([2, 3], rest.Select(item => item.Id));
    }

    [Fact]
    public void MapGivesTheRowTheReaderIsOn()
    {
        using SqliteDataReader reader = Read(ItemSql);
        List<Item> items = [];

        while (reader.Read())
        {
            items.Add(Mapper<Item>.Map(reader));
        }

        Assert.Equal(Text(ExpectedItems()), Text(items));
        Assert.Equal(["Anvil", null, "Hammer"], items.Select(item => item.Name));
    }

    [Fact]
    public void AMethodFromForHoldsAcrossRows()
    {
        using SqliteDataReader reader = Read(ItemSql);
        Assert.True(reader.Read());
        Func<SqliteDataReader, Item> map = Mapper<Item>.For(reader);
        List<Item> items = [map(reader)];

        while (reader.Read())
        {
            items.Add(map(reader));
        }

        Assert.Equal([1, 2, 3], items.Select(item => item.Id));
        Assert.Equal("Hammer", items[2].Name);
    }

    [Fact]
    public void AMethodFromForOnADbDataReaderHoldsAcrossRows()
    {
        using SqliteDataReader sqlite = Read(ItemSql);
        DbDataReader reader = sqlite;
        Assert.True(reader.Read());
        Func<DbDataReader, Item> map = Mapper<Item>.For(reader);
        List<Item> items = [map(reader)];

        while (reader.Read())
        {
            items.Add(map(reader));
        }

        Assert.Equal([1, 2, 3], items.Select(item => item.Id));
    }

    [Fact]
    public void AMethodFromForOnAReaderDeclaredAsIDataReaderHoldsAcrossRows()
    {
        using SqliteDataReader sqlite = Read(ItemSql);
        IDataReader reader = sqlite;
        Assert.True(reader.Read());
        Func<IDataReader, Item> map = Mapper<Item>.For(reader);
        List<Item> items = [map(reader)];

        while (reader.Read())
        {
            items.Add(map(reader));
        }

        Assert.Equal([1, 2, 3], items.Select(item => item.Id));
    }

    [Fact]
    public async Task MapAllAsyncReadsTheRemainingRows()
    {
#if !NETFRAMEWORK
        await
#endif
        using SqliteDataReader reader = Read(ItemSql);

        List<Item> items = await Mapper<Item>.MapAllAsync(reader);

        Assert.Equal(Text(ExpectedItems()), Text(items));
    }

    [Fact]
    public void AReaderThatIsNotADbDataReaderMapsThroughTheInterface()
    {
        using SqliteDataReader inner = Read(ItemSql);
        IDataReader plain = new PlainReader(inner);

        List<Item> items = Mapper<Item>.MapAll(plain);

        Assert.Equal(Text(ExpectedItems()), Text(items));
    }

    [Fact]
    public void AReaderThatIsNotADbDataReaderMapsTheCurrentRow()
    {
        using SqliteDataReader inner = Read(ItemSql);
        IDataReader plain = new PlainReader(inner);
        List<Item> items = [];

        while (plain.Read())
        {
            items.Add(Mapper<Item>.Map(plain));
        }

        Assert.Equal([1, 2, 3], items.Select(item => item.Id));
        Assert.Equal("Anvil", items[0].Name);
    }

    [Fact]
    public void AMethodFromForOnAReaderThatIsNotADbDataReaderHoldsAcrossRows()
    {
        using SqliteDataReader inner = Read(ItemSql);
        IDataReader plain = new PlainReader(inner);
        Assert.True(plain.Read());
        Func<IDataReader, Item> map = Mapper<Item>.For(plain);
        List<Item> items = [map(plain)];

        while (plain.Read())
        {
            items.Add(map(plain));
        }

        Assert.Equal([1, 2, 3], items.Select(item => item.Id));
    }

    [Fact]
    public void ReaderRowsMapToARecord()
    {
        using SqliteDataReader reader = Read(ItemSql);

        List<ItemRecord> records = Mapper<ItemRecord>.MapAll(reader);

        Assert.Equal(
            [new ItemRecord(1, "Anvil", 22.5), new ItemRecord(2, null, 0), new ItemRecord(3, "Hammer", 1.25)],
            records);
    }

    [Fact]
    public void ReaderRowsMapToASingleValue()
    {
        using SqliteDataReader reader = Read("select Id from Item order by Id");

        List<long> ids = Mapper<long>.MapAll(reader);

        Assert.Equal([1L, 2L, 3L], ids);
    }

    [Fact]
    public void TheRowAReaderIsOnMapsToASingleValue()
    {
        using SqliteDataReader reader = Read("select Id from Item order by Id");
        List<long> ids = [];

        while (reader.Read())
        {
            ids.Add(Mapper<long>.Map(reader));
        }

        Assert.Equal([1L, 2L, 3L], ids);
    }

    [Fact]
    public void ReaderRowsMapToATuple()
    {
        using SqliteDataReader reader = Read(ItemSql);

        List<(int, string?, double)> tuples = Mapper<(int, string?, double)>.MapAll(reader);

        Assert.Equal([(1, "Anvil", 22.5), (2, null, 0.0), (3, "Hammer", 1.25)], tuples);
    }

    [Fact]
    public void ReaderRowsMapToADictionary()
    {
        using SqliteDataReader reader = Read(ItemSql);

        List<Dictionary<string, object?>> rows = Mapper<Dictionary<string, object?>>.MapAll(reader);

        Assert.Equal(3, rows.Count);
        Assert.Equal([1, 2, 3], rows.Select(row => Convert.ToInt32(row["Id"])));
        Assert.Equal("Anvil", rows[0]["Name"]);
        Assert.Null(rows[1]["Name"]);
        Assert.Equal([22.5, 0.0, 1.25], rows.Select(row => Convert.ToDouble(row["Weight"])));
    }

    [Fact]
    public void ATableAndADataRowMapToATupleAndADictionary()
    {
        DataTable table = ItemTable();

        List<(int, string?, double)> tuples = Mapper<(int, string?, double)>.MapAll(table);
        Dictionary<string, object?> first = Mapper<Dictionary<string, object?>>.Map(table.Rows[0]);

        Assert.Equal([(1, "Anvil", 22.5), (2, null, 0.0), (3, "Hammer", 1.25)], tuples);
        Assert.Equal(1, Convert.ToInt32(first["Id"]));
        Assert.Equal("Anvil", first["Name"]);
        Assert.Equal(22.5, Convert.ToDouble(first["Weight"]));
    }

    // 8. Two result shapes

    [Fact]
    public void TwoResultShapesForOneTargetBothMap()
    {
        using SqliteDataReader first = Read("select Id, Name, Weight from Item where Id = 1");
        using SqliteDataReader second = Read("select Weight, Name, Id from Item where Id = 1");

        Assert.True(first.Read());
        Assert.True(second.Read());

        Item a = Mapper<Item>.Map(first);
        Item b = Mapper<Item>.Map(second);

        Assert.Equal((1, "Anvil", 22.5), (a.Id, a.Name, a.Weight));
        Assert.Equal((1, "Anvil", 22.5), (b.Id, b.Name, b.Weight));
    }

    [Fact]
    public void TwoResultShapesForOneTargetBothMapAll()
    {
        using SqliteDataReader first = Read(ItemSql);
        using SqliteDataReader second = Read("select Weight, Name, Id from Item order by Id");

        List<Item> a = Mapper<Item>.MapAll(first);
        List<Item> b = Mapper<Item>.MapAll(second);

        Assert.Equal(Text(ExpectedItems()), Text(a));
        Assert.Equal(Text(ExpectedItems()), Text(b));
    }

    [Fact]
    public void MethodsFromForKeepTheirOwnShape()
    {
        using SqliteDataReader first = Read("select Id, Name, Weight from Item where Id = 1");
        using SqliteDataReader second = Read("select Weight, Name, Id from Item where Id = 3");
        Assert.True(first.Read());
        Assert.True(second.Read());

        Func<SqliteDataReader, Item> mapFirst = Mapper<Item>.For(first);
        Func<SqliteDataReader, Item> mapSecond = Mapper<Item>.For(second);

        Assert.Equal("Anvil", mapFirst(first).Name);
        Assert.Equal("Hammer", mapSecond(second).Name);
        Assert.Equal(3, mapSecond(second).Id);
    }

    // 9. Collections

    [Fact]
    public void MapAllOverAListMapsEachElement()
    {
        List<SourceA> sources = [new() { Id = 1, Name = "one" }, new() { Id = 2, Name = "two" }];

        List<Flat> result = Mapper<Flat>.MapAll(sources);

        Assert.Equal(Text(Mapper<SourceA, Flat>.MapAll(sources)), Text(result));
        Assert.Equal([1, 2], result.Select(flat => flat.Id));
        Assert.Equal(["one", "two"], result.Select(flat => flat.Name));
    }

    [Fact]
    public void MapAllOverAnArrayMapsEachElement()
    {
        SourceA[] sources = [new() { Id = 1, Name = "one" }, new() { Id = 2, Name = "two" }];

        List<Flat> result = Mapper<Flat>.MapAll(sources);

        Assert.Equal(Text(Mapper<SourceA, Flat>.MapAll(sources)), Text(result));
        Assert.Equal([1, 2], result.Select(flat => flat.Id));
        Assert.Equal(["one", "two"], result.Select(flat => flat.Name));
    }

    [Fact]
    public void MapAllOverALazySequenceMapsEachElement()
    {
        List<Flat> result = Mapper<Flat>.MapAll(LazySources());

        Assert.Equal(Text(Mapper<SourceA, Flat>.MapAll(LazySources())), Text(result));
        Assert.Equal([1, 2, 3], result.Select(flat => flat.Id));
        Assert.Equal(["one", "two", "three"], result.Select(flat => flat.Name));
    }

    [Fact]
    public void MapAllOverAHashSetMapsEachElement()
    {
        HashSet<SourceA> sources = [new() { Id = 1, Name = "one" }, new() { Id = 2, Name = "two" }];

        List<Flat> result = Mapper<Flat>.MapAll(sources);

        Assert.Equal(2, result.Count);
        Assert.Equal(new[] { "one", "two" }, result.Select(flat => flat.Name).Order());
    }

    [Fact]
    public void MapAllOverAListOfObjectsMapsEachAsItsOwnClass()
    {
        List<object> sources =
        [
            new SourceA { Id = 1, Name = "one" },
            new SourceB { Id = 2, Name = "two", Extra = "x" },
            new { Id = 3, Name = "three" },
            new Dictionary<string, object?> { ["Id"] = 4, ["Name"] = "four" },
        ];

        List<Flat> result = Mapper<Flat>.MapAll(sources);

        Assert.Equal([1, 2, 3, 4], result.Select(flat => flat.Id));
        Assert.Equal(["one", "two", "three", "four"], result.Select(flat => flat.Name));
    }

    [Fact]
    public void MapAllOverAListOfObjectsMayHoldRows()
    {
        DataTable table = ItemTable();
        List<object> sources = [table.Rows[0], new Item { Id = 9, Name = "Plain" }, table.Rows[2]];

        List<Item> result = Mapper<Item>.MapAll(sources);

        Assert.Equal([1, 9, 3], result.Select(item => item.Id));
        Assert.Equal(["Anvil", "Plain", "Hammer"], result.Select(item => item.Name));
    }

    [Fact]
    public void MapAllOverAListOfDictionariesMapsEachElement()
    {
        List<Dictionary<string, object?>> sources =
        [
            new() { ["Id"] = 1, ["Name"] = "one" },
            new() { ["Id"] = 2, ["Name"] = "two" },
        ];

        List<Flat> result = Mapper<Flat>.MapAll(sources);

        Assert.Equal(Text(Mapper<Dictionary<string, object?>, Flat>.MapAll(sources)), Text(result));
        Assert.Equal([1, 2], result.Select(flat => flat.Id));
        Assert.Equal(["one", "two"], result.Select(flat => flat.Name));
    }

    [Fact]
    public void MapAllOverAnEmptyListGivesAnEmptyList()
    {
        Assert.Empty(Mapper<Flat>.MapAll(new List<SourceA>()));
        Assert.Empty(Mapper<Flat>.MapAll(Array.Empty<SourceA>()));
    }

    // 10. Errors and filling

    [Fact]
    public void MapAllOfASingleObjectThrows()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.MapAll(new SourceA { Id = 1 }));
    }

    [Fact]
    public void MapAllOfAStringThrows()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.MapAll("text"));
    }

    [Fact]
    public void MapAllOfADictionaryThrows()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.MapAll(new Dictionary<string, object?> { ["Id"] = 1 }));
        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.MapAll(new Dictionary<string, string> { ["Id"] = "1" }));
    }

    [Fact]
    public void MapAllOfASingleObjectDeclaredAsObjectThrows()
    {
        object source = new SourceA { Id = 1 };

        Assert.Throws<InvalidOperationException>(() => Mapper<Flat>.MapAll(source));
    }

    [Fact]
    public void AnExistingObjectIsFilledFromARow()
    {
        DataTable table = ItemTable();
        Item existing = new() { Name = "kept" };

        Item filled = Mapper<Item>.Map(table.Rows[0], existing);

        Assert.Same(existing, filled);
        Assert.Equal((1, "Anvil", 22.5), (filled.Id, filled.Name, filled.Weight));
    }

    [Fact]
    public void AnExistingObjectIsFilledFromTheRowAReaderIsOn()
    {
        using SqliteDataReader reader = Read(ItemSql);
        Assert.True(reader.Read());
        Assert.True(reader.Read());
        Item existing = new() { Name = "kept" };

        Item filled = Mapper<Item>.Map(reader, existing);

        // Row 2 has no name: a null column leaves the member as it was.
        Assert.Same(existing, filled);
        Assert.Equal((2, "kept", 0.0), (filled.Id, filled.Name, filled.Weight));
    }

    [Fact]
    public void FillingAnExistingObjectReturnsTheSameInstance()
    {
        SourceA source = new() { Id = 4, Name = "Ada" };
        Flat target = new() { Id = 1, Name = "before" };

        Flat result = Mapper<Flat>.Map(source, target);

        Assert.Same(target, result);
        Assert.Equal((4, "Ada"), (target.Id, target.Name));
    }

    [Fact]
    public void FillingAnExistingObjectFromASourceDeclaredAsObjectReturnsTheSameInstance()
    {
        object source = new SourceA { Id = 4, Name = "Ada" };
        Flat target = new() { Id = 1, Name = "before" };

        Flat result = Mapper<Flat>.Map(source, target);

        Assert.Same(target, result);
        Assert.Equal((4, "Ada"), (target.Id, target.Name));
    }

    [Fact]
    public void FillingAnExistingObjectFromADictionaryReturnsTheSameInstance()
    {
        Dictionary<string, object?> source = new() { ["Id"] = 8, ["Name"] = "Ada" };
        Flat target = new();

        Flat result = Mapper<Flat>.Map(source, target);

        Assert.Same(target, result);
        Assert.Equal((8, "Ada"), (target.Id, target.Name));
    }

    // 11. For

    [Fact]
    public void ForGivesAMethodThatMapsObjects()
    {
        SourceA first = new() { Id = 1, Name = "one" };
        SourceA second = new() { Id = 2, Name = "two" };

        Func<SourceA, Flat> map = Mapper<Flat>.For(first);

        Assert.Equal((1, "one"), (map(first).Id, map(first).Name));
        Assert.Equal((2, "two"), (map(second).Id, map(second).Name));
    }

    [Fact]
    public void ForGivesAMethodThatMapsDictionaries()
    {
        Dictionary<string, object?> source = new() { ["Id"] = 6, ["Name"] = "six" };

        Func<Dictionary<string, object?>, Flat> map = Mapper<Flat>.For(source);

        Assert.Equal((6, "six"), (map(source).Id, map(source).Name));
    }

    [Fact]
    public void ForGivesAMethodThatMapsRows()
    {
        DataTable table = ItemTable();

        Func<DataRow, Item> map = Mapper<Item>.For(table.Rows[0]);

        Item second = map(table.Rows[1]);

        Assert.Equal(Text(Mapper<Item>.Map(table.Rows[1])), Text(second));
        Assert.Equal((2, null, 0.0), (second.Id, second.Name, second.Weight));
        Assert.Equal("Hammer", map(table.Rows[2]).Name);
    }

    [Fact]
    public void ForOfASourceDeclaredAsObjectIsTheMethodOfItsRunTimeType()
    {
        object first = new SourceA { Id = 1, Name = "one" };

        Func<object, Flat> map = Mapper<Flat>.For(first);

        Assert.Equal("one", map(first).Name);
        Assert.Equal("again", map(new SourceA { Id = 3, Name = "again" }).Name);

        // It is the method for sources shaped like the first: another class is not one of them.
        Assert.Throws<InvalidCastException>(() => map(new SourceB { Id = 2, Name = "two" }));
    }

    [Fact]
    public void ForOfADataTableThrows()
    {
        DataTable table = ItemTable();

        Assert.Throws<InvalidOperationException>(() => Mapper<Item>.For(table));
    }

    /// <summary>A reader that is not a DbDataReader, over a real one.</summary>
    private sealed class PlainReader(DbDataReader inner) : IDataReader
    {
        public object this[int i] => inner[i];

        public object this[string name] => inner[name];

        public int Depth => inner.Depth;

        public bool IsClosed => inner.IsClosed;

        public int RecordsAffected => inner.RecordsAffected;

        public int FieldCount => inner.FieldCount;

        public void Close() => inner.Close();

        public void Dispose() => inner.Dispose();

        public bool GetBoolean(int i) => inner.GetBoolean(i);

        public byte GetByte(int i) => inner.GetByte(i);

        public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length)
            => inner.GetBytes(i, fieldOffset, buffer, bufferoffset, length);

        public char GetChar(int i) => inner.GetChar(i);

        public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length)
            => inner.GetChars(i, fieldoffset, buffer, bufferoffset, length);

        public IDataReader GetData(int i) => throw new NotSupportedException();

        public string GetDataTypeName(int i) => inner.GetDataTypeName(i);

        public DateTime GetDateTime(int i) => inner.GetDateTime(i);

        public decimal GetDecimal(int i) => inner.GetDecimal(i);

        public double GetDouble(int i) => inner.GetDouble(i);

        public Type GetFieldType(int i) => inner.GetFieldType(i);

        public float GetFloat(int i) => inner.GetFloat(i);

        public Guid GetGuid(int i) => inner.GetGuid(i);

        public short GetInt16(int i) => inner.GetInt16(i);

        public int GetInt32(int i) => inner.GetInt32(i);

        public long GetInt64(int i) => inner.GetInt64(i);

        public string GetName(int i) => inner.GetName(i);

        public int GetOrdinal(string name) => inner.GetOrdinal(name);

        public DataTable? GetSchemaTable() => inner.GetSchemaTable();

        public string GetString(int i) => inner.GetString(i);

        public object GetValue(int i) => inner.GetValue(i);

        public int GetValues(object[] values) => inner.GetValues(values);

        public bool IsDBNull(int i) => inner.IsDBNull(i);

        public bool NextResult() => inner.NextResult();

        public bool Read() => inner.Read();
    }
}
