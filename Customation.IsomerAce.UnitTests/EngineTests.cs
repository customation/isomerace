using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Collections;
using System.Data.Common;
using System.Data;
using System.Dynamic;
using System.Text.Json;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// One engine, several sources. The tuned source for a reader class, the
/// general one for any <see cref="IDataReader"/> and the one for
/// <see cref="DataRow"/> must map alike; what the engine learned from objects
/// works on rows; and a dictionary is a source like any other.
/// </summary>
public sealed class EngineTests : IDisposable
{
    public enum Kind
    {
        Book = 1,
        Tool = 2,
    }

    public class Item
    {
        public int Id { get; set; }
        public string? Name { get; set; } = "unnamed";
        public decimal Price { get; set; }
        public double Weight { get; set; }
        public bool InStock { get; set; }
        public DateTime Added { get; set; }
#if NET8_0_OR_GREATER
        public DateOnly? Discontinued { get; set; }
#endif
        public Guid Reference { get; set; }
        public Kind Kind { get; set; }
        public Kind? SecondKind { get; set; }
        public byte[]? Image { get; set; }
        public short? Shelf { get; set; }
        public object? Anything { get; set; }
    }

    public record ItemSummary(long Id, string Name, int NameLength = -1, string Missing = "default");

    public struct ItemPoint
    {
        public int Id;
        public double Weight;
    }

    public class Address
    {
        public string? City { get; set; }
        public string? Street { get; set; }
    }

    public class Customer
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public Address? Address { get; set; }
    }

    public class Order
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public Customer? Customer { get; set; }
        public Address? ShipTo { get; set; }
        public string Note { get; set; } = "none";
    }

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public EngineTests()
    {
        _connection.Open();
        Execute("""
            create table Item (
                Id integer primary key, Name text, Price text, Weight real, InStock integer,
                Added text, Discontinued text, Reference text, Kind integer, SecondKind text,
                Image blob, Shelf integer, Anything integer)
            """);
        Execute("""
            insert into Item values
                (1, 'Anvil', '149.90', 22.5, 1, '2011-09-08 13:01:56', '2026-12-15', '7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11', 2, 'book', x'0102', 4, 9),
                (2, null, '0', 0, 0, '2026-12-15 00:00:00', null, '00000000-0000-0000-0000-000000000000', 1, null, null, null, null)
            """);
    }

    private readonly List<SqliteCommand> _commands = [];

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

    /// <summary>The same result through each source, as text to compare.</summary>
    private (string Tuned, string General, string Rows) Through<T>(string sql)
    {
        using SqliteDataReader tuned = Read(sql);
        using SqliteDataReader inner = Read(sql);
        using SqliteDataReader forTable = Read(sql);

        DataTable table = new();
        for (int i = 0; i < forTable.FieldCount; i++)
        {
            table.Columns.Add(forTable.GetName(i), forTable.GetFieldType(i));
        }

        while (forTable.Read())
        {
            object[] values = new object[forTable.FieldCount];
            forTable.GetValues(values);
            table.Rows.Add(values);
        }

        return (
            JsonSerializer.Serialize(Mapper<T>.MapAll(tuned), Json),
            JsonSerializer.Serialize(Mapper<T>.MapAll((IDataReader)new PlainReader(inner)), Json),
            JsonSerializer.Serialize(Mapper<T>.MapAll(table), Json));
    }

    private void AssertAlike<T>(string sql, string? contains = null)
    {
        (string tuned, string general, string rows) = Through<T>(sql);

        Assert.Equal(tuned, general);
        Assert.Equal(tuned, rows);

        if (contains != null)
        {
            Assert.Contains(contains, tuned);
        }
    }

    [Fact]
    public void EverySourceMapsAlike()
    {
        AssertAlike<Item>("select * from Item order by Id", "\"Name\":\"Anvil\"");
        AssertAlike<Item>("select * from Item order by Id", "\"Name\":\"unnamed\"");
        AssertAlike<ItemSummary>("select Id, Name, length(Name) as NameLength from Item where Id = 1", "\"Missing\":\"default\"");
        AssertAlike<ItemPoint>("select Id, Weight from Item order by Id", "\"Weight\":22.5");
        AssertAlike<(int, string?, double)>("select Id, Name, Weight from Item order by Id", "\"Item2\":\"Anvil\"");
        AssertAlike<int>("select Id from Item order by Id", "[1,2]");
        AssertAlike<Kind?>("select SecondKind from Item order by Id", "[1,null]");
        AssertAlike<string>("select Price from Item order by Id");
        AssertAlike<Dictionary<string, object?>>("select Id, Name from Item order by Id", "\"Name\":null");
        AssertAlike<Order>(
            "select 1 as Id, 7 as CustomerId, 'Ada' as customer_name, 'Oslo' as customer_address_city", "\"City\":\"Oslo\"");
    }

    [Fact]
    public void AReaderThatIsNotADbDataReaderIsReadThroughTheInterface()
    {
        using SqliteDataReader inner = Read("select * from Item order by Id");

        List<Item> items = Mapper<Item>.MapAll((IDataReader)new PlainReader(inner));

        Assert.Equal(["Anvil", "unnamed"], items.Select(item => item.Name));
        Assert.Equal(149.90m, items[0].Price);
        Assert.Equal(Kind.Book, items[0].SecondKind);
        Assert.Equal(9L, items[0].Anything);
        Assert.Null(items[1].Shelf);
    }

    [Fact]
    public void SaysWhichColumnFailedWhateverTheSource()
    {
        using SqliteDataReader inner = Read("select 'heavy' as Weight");

        DataException exception = Assert.Throws<DataException>(
            () => Mapper<Item>.MapAll((IDataReader)new PlainReader(inner)));

        Assert.StartsWith("Column 'Weight' (String) could not be read into Item.Weight (Double)", exception.Message);
    }

    [Fact]
    public void ARowBuildsNestedObjectsFromPrefixedColumns()
    {
        using SqliteDataReader reader = Read(
            "select 1 as Id, 7 as CustomerId, 'Ada' as customer_name, 'Oslo' as customer_address_city");

        Order order = Assert.Single(Mapper<Order>.MapAll(reader));

        Assert.Equal((1, 7), (order.Id, order.CustomerId));
        Assert.Equal("Ada", order.Customer!.Name);
        Assert.Equal("Oslo", order.Customer.Address!.City);
        Assert.Null(order.Customer.Address.Street);
        Assert.Null(order.ShipTo);
        Assert.Equal("none", order.Note);

        // The column went to Order.CustomerId; a column is read once.
        Assert.Equal(0, order.Customer.Id);
    }

    [Fact]
    public void ARowWithoutValuesForANestedObjectLeavesItNull()
    {
        using SqliteDataReader reader = Read("""
            select 1 as Id, null as CustomerName, null as CustomerAddressCity
            union all select 2, null, 'Oslo'
            union all select 3, 'Ada', null
            """);

        List<Order> orders = Mapper<Order>.MapAll(reader);

        Assert.Null(orders[0].Customer);
        Assert.Null(orders[1].Customer!.Name);
        Assert.Equal("Oslo", orders[1].Customer!.Address!.City);
        Assert.Equal("Ada", orders[2].Customer!.Name);
        Assert.Null(orders[2].Customer!.Address);
    }

    public class Person
    {
        public int Id { get; set; }
        public string Name { get; set; } = "unnamed";
        public Kind Kind { get; set; }
        public DateTime? Born { get; set; }
        public Address? Home { get; set; }
        public long Visits { get; set; } = -1;
    }

    public record PersonRecord(int Id, string Name, int Score = 5);

    private sealed class Moments
    {
        public DateTime Utc { get; set; }
        public DateTime Clock { get; set; }
        public DateTimeOffset Offset { get; set; }
    }

    private sealed class MomentText
    {
        public string? Utc { get; set; }
        public string? Clock { get; set; }
        public string? Offset { get; set; }
    }

    [Fact]
    public void TextEndingInZIsAUtcDateTimeAndTextWithoutAZoneIsUnspecified()
    {
        Moments moments = Mapper<Moments>.Map(new Dictionary<string, object?>
        {
            ["Utc"] = "2026-01-02T03:04:05.1234567Z",
            ["Clock"] = "2026-01-02T03:04:05.1234567",
            ["Offset"] = "2026-01-02T03:04:05+02:00",
        });

        Assert.Equal(DateTimeKind.Utc, moments.Utc.Kind);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567), moments.Utc);
        Assert.Equal(DateTimeKind.Unspecified, moments.Clock.Kind);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234567), moments.Clock);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2)), moments.Offset);

        // A zone-less text read into a DateTimeOffset is taken as UTC.
        Moments assumed = Mapper<Moments>.Map(new Dictionary<string, object?> { ["Offset"] = "2026-01-02T03:04:05" });
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), assumed.Offset);
    }

    [Fact]
    public void ADateTimeWrittenToTextAndReadBackHasTheSameTicksAndKind()
    {
        foreach (DateTimeKind kind in new[] { DateTimeKind.Utc, DateTimeKind.Unspecified })
        {
            DateTime original = new DateTime(2026, 1, 2, 3, 4, 5, kind).AddTicks(1234567);

            MomentText text = Mapper<MomentText>.Map(new Dictionary<string, object?> { ["Utc"] = original });
            DateTime back = Mapper<Moments>.Map(new Dictionary<string, object?> { ["Utc"] = text.Utc }).Utc;

            Assert.Equal(original.Ticks, back.Ticks);
            Assert.Equal(kind, back.Kind);
        }

        MomentText offset = Mapper<MomentText>.Map(new Dictionary<string, object?> { ["Offset"] = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-3)) });
        Assert.Equal("2026-01-02T03:04:05-03:00", offset.Offset);
    }

    [Fact]
    public void AGuidConvertsToBytesAndBackAndADateTimeOffsetToItsUtcMoment()
    {
        Guid guid = Guid.NewGuid();
        DateTimeOffset moment = new(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(5));

        Blob blob = Mapper<Blob>.Map(new Dictionary<string, object?> { ["Data"] = guid });
        Assert.Equal(guid.ToByteArray(), blob.Data);
        Assert.Equal(guid, Mapper<Wrapped>.Map(new Dictionary<string, object?> { ["Id"] = blob.Data }).Id);

        Moments converted = Mapper<Moments>.Map(new Dictionary<string, object?> { ["Utc"] = moment });
        Assert.Equal(DateTimeKind.Utc, converted.Utc.Kind);
        Assert.Equal(moment.UtcDateTime, converted.Utc);
    }

    private sealed class Blob
    {
        public byte[]? Data { get; set; }
    }

    private sealed class Wrapped
    {
        public Guid Id { get; set; }
    }

    [Fact]
    public void AnErrorAboutASingleValueTargetNamesItsTypeReadably()
    {
        DataTable table = new();
        table.Columns.Add("When", typeof(DateTime));
        table.Rows.Add(DateTime.Now);
        using DataTableReader reader = table.CreateDataReader();
        Assert.True(reader.Read());

        Exception error = Assert.ThrowsAny<Exception>(() => Mapper<long?>.Map(reader));

        Assert.Contains("Int64?", error.Message);
        Assert.DoesNotContain("`", error.Message);
    }

    [Fact]
    public void ADictionaryIsASource()
    {
        Dictionary<string, object?> values = new()
        {
            ["Id"] = 7L,
            ["Name"] = "Ada",
            ["Kind"] = "tool",
            ["Born"] = new DateTime(1815, 12, 10),
            ["Home"] = new Dictionary<string, object?> { ["City"] = "London" },
            ["Visits"] = null,
            ["Unknown"] = 1,
        };

        Person person = Mapper<Dictionary<string, object?>, Person>.Map(values);
        Person viaInterface = Mapper<IReadOnlyDictionary<string, object?>, Person>.Map(values);
        Person atRunTime = Mapper<Person>.Map((object)values);

        foreach (Person mapped in new[] { person, viaInterface, atRunTime })
        {
            Assert.Equal((7, "Ada", Kind.Tool), (mapped.Id, mapped.Name, mapped.Kind));
            Assert.Equal(new DateTime(1815, 12, 10), mapped.Born);
            Assert.Equal("London", mapped.Home!.City);
            Assert.Equal(-1, mapped.Visits);
        }

        Person empty = Mapper<Dictionary<string, object?>, Person>.Map([]);
        Assert.Equal((0, "unnamed", -1L), (empty.Id, empty.Name, empty.Visits));
        Assert.Null(Mapper<Dictionary<string, object?>, Person>.Map(null!));
    }

    [Fact]
    public void ADictionaryFillsRecordsAndExistingObjects()
    {
        PersonRecord record = Mapper<Dictionary<string, object?>, PersonRecord>.Map(
            new Dictionary<string, object?> { ["Id"] = 3, ["Name"] = "Byron" });

        Assert.Equal(new PersonRecord(3, "Byron", 0), record);

        Person existing = new() { Id = 1, Name = "Ada", Visits = 4 };
        Mapper<Dictionary<string, int>, Person>.Map(new Dictionary<string, int> { ["Visits"] = 9 }, existing);

        Assert.Equal((1, "Ada", 9L), (existing.Id, existing.Name, existing.Visits));
    }

    [Fact]
    public void ARowReadWithoutATypeCanBeGivenOneLater()
    {
        using SqliteDataReader asDictionary = Read("select * from Item where Id = 1");
        using SqliteDataReader asDynamic = Read("select * from Item where Id = 1");

        Dictionary<string, object?> row = Assert.Single(Mapper<Dictionary<string, object?>>.MapAll(asDictionary));
        ExpandoObject expando = (ExpandoObject)Assert.Single(Mapper<dynamic>.MapAll(asDynamic));

        Item fromDictionary = Mapper<Dictionary<string, object?>, Item>.Map(row);
        Item fromDynamic = Mapper<Item>.Map((object)expando);

        foreach (Item item in new[] { fromDictionary, fromDynamic })
        {
            Assert.Equal((1, "Anvil", 149.90m, Kind.Tool), (item.Id, item.Name, item.Price, item.Kind));
            Assert.Equal(new DateTime(2011, 9, 8, 13, 1, 56), item.Added);
            Assert.Equal(Kind.Book, item.SecondKind);
            Assert.Equal((short)4, item.Shelf);
        }
    }

    public class Loose
    {
        public object? Value { get; set; }
        public object? Text { get; set; }
    }

    public class Strict
    {
        public int Value { get; set; }
        public Kind Text { get; set; }
    }

    [Fact]
    public void AMemberTypedAsObjectIsConvertedByWhatItHolds()
    {
        Strict strict = Mapper<Loose, Strict>.Map(new Loose { Value = 12L, Text = "book" });

        Assert.Equal((12, Kind.Book), (strict.Value, strict.Text));
        Assert.Equal(0, Mapper<Loose, Strict>.Map(new Loose()).Value);
    }

    /// <summary>A reader that is only an <see cref="IDataReader"/>, so nothing can bind to its class.</summary>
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
