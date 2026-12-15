using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A sequence given to <c>MapAll</c> is copied like <c>Map</c> copies one
/// item, and an existing object can be filled from a row or the row a reader
/// is on.
/// </summary>
public sealed class CopyAndFillTests : IDisposable
{
    public enum GadgetKind
    {
        None = 0,
        Book = 1,
        Tool = 2,
    }

    private sealed class Child
    {
        public int Id { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Parcel
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public Child? Main { get; set; }

        public List<Child> Kids { get; set; } = [];
    }

    private sealed class Shipment
    {
        public int Id { get; set; }

        public Child[]? Kids { get; set; }
    }

    private sealed record Pin(int X, string Label);

    private struct Spot
    {
        public int X;
        public int Y;
    }

    private class Base
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private sealed class Derived : Base
    {
        public string? Extra { get; set; }
    }

    private sealed class Gadget
    {
        public int Id { get; set; } = -1;

        public string? Name { get; set; } = "unnamed";

        public double Weight { get; set; } = -1;

        [SourceName("code")]
        public string? Sku { get; set; } = "no sku";

        public string? FullName { get; set; } = "no full name";

        public int Count { get; set; } = -1;

        public GadgetKind Kind { get; set; } = GadgetKind.Tool;

        public int? Stock { get; set; } = -5;
    }

    private sealed class Customer
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public int CustomerId { get; set; }

        public Customer? Customer { get; set; }
    }

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly List<SqliteCommand> _commands = [];

    public CopyAndFillTests() => _connection.Open();

    public void Dispose()
    {
        _commands.ForEach(command => command.Dispose());
        _connection.Dispose();
    }

    private SqliteDataReader Read(string sql)
    {
        // Disposing the command would close its reader; they go together at the end.
        SqliteCommand command = _connection.CreateCommand();
        _commands.Add(command);
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private SqliteDataReader FirstRow(string sql)
    {
        SqliteDataReader reader = Read(sql);
        Assert.True(reader.Read());
        return reader;
    }

    private const string GadgetSql = "select 3 as Id, 'Anvil' as Name, 22.5 as Weight, null as FullName, 'x' as Unrelated";

    /// <summary>What <see cref="GadgetSql"/> sets, and what its null and missing columns leave.</summary>
    private static void AssertFilledFromGadgetSql(Gadget gadget)
    {
        Assert.Equal(3, gadget.Id);
        Assert.Equal("Anvil", gadget.Name);
        Assert.Equal(22.5, gadget.Weight);
        Assert.Equal("no full name", gadget.FullName);
        Assert.Equal("no sku", gadget.Sku);
        Assert.Equal(-1, gadget.Count);
        Assert.Equal(GadgetKind.Tool, gadget.Kind);
        Assert.Equal(-5, gadget.Stock);
    }

    private static DataTable GadgetTable()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Weight", typeof(double));
        table.Columns.Add("Unrelated", typeof(string));
        return table;
    }

    // ---- A: MapAll copies like Map ----

    private static Parcel MakeParcel(int id)
        => new()
        {
            Id = id,
            Name = $"parcel {id}",
            Main = new Child { Id = id * 10, Label = "main" },
            Kids = [new Child { Id = id * 100, Label = "kid" }],
        };

    private static void AssertCopy(Parcel source, Parcel copy)
    {
        Assert.NotSame(source, copy);
        Assert.Equal(source.Id, copy.Id);
        Assert.Equal(source.Name, copy.Name);
    }

    [Fact]
    public void MapAllOfAListOfAClassGivesNewObjectsWithTheSameValues()
    {
        List<Parcel> sources = [MakeParcel(1), MakeParcel(2), MakeParcel(3)];

        List<Parcel> copies = Mapper<Parcel>.MapAll(sources);

        Assert.Equal(3, copies.Count);
        for (int i = 0; i < sources.Count; i++)
        {
            AssertCopy(sources[i], copies[i]);
        }

        Assert.Equal(["parcel 1", "parcel 2", "parcel 3"], copies.Select(copy => copy.Name));
    }

    [Fact]
    public void MapAllOfAnArrayOfAClassGivesNewObjectsWithTheSameValues()
    {
        Parcel[] sources = [MakeParcel(1), MakeParcel(2)];

        List<Parcel> copies = Mapper<Parcel>.MapAll(sources);

        Assert.Equal(2, copies.Count);
        AssertCopy(sources[0], copies[0]);
        AssertCopy(sources[1], copies[1]);
    }

    [Fact]
    public void MapAllOfALazySequenceOfAClassGivesNewObjectsWithTheSameValues()
    {
        IEnumerable<Parcel> sources = Enumerable.Range(1, 3).Select(MakeParcel);

        List<Parcel> copies = Mapper<Parcel>.MapAll(sources);

        Assert.Equal([1, 2, 3], copies.Select(copy => copy.Id));
        Assert.Equal(["parcel 1", "parcel 2", "parcel 3"], copies.Select(copy => copy.Name));
    }

    [Fact]
    public void MapAllOfAPairNamingBothTypesGivesNewObjectsWithTheSameValues()
    {
        List<Parcel> sources = [MakeParcel(1), MakeParcel(2)];

        List<Parcel> copies = Mapper<Parcel, Parcel>.MapAll(sources);

        Assert.Equal(2, copies.Count);
        AssertCopy(sources[0], copies[0]);
        AssertCopy(sources[1], copies[1]);
    }

    [Fact]
    public void MapAllGivesWhatMapGivesForEachItem()
    {
        List<Parcel> sources = [MakeParcel(1), MakeParcel(2)];

        List<Parcel> all = Mapper<Parcel>.MapAll(sources);

        for (int i = 0; i < sources.Count; i++)
        {
            Parcel one = Mapper<Parcel>.Map(sources[i]);

            Assert.NotSame(one, all[i]);
            Assert.Equal(one.Id, all[i].Id);
            Assert.Equal(one.Name, all[i].Name);
            Assert.Same(one.Main, all[i].Main);
            Assert.Same(one.Kids, all[i].Kids);
        }
    }

    [Fact]
    public void ACopyIsOneLevelDeepSoANestedObjectIsTheSameInstance()
    {
        Parcel source = MakeParcel(1);

        Parcel copy = Mapper<Parcel>.MapAll(new List<Parcel> { source })[0];

        Assert.NotSame(source, copy);
        Assert.Same(source.Main, copy.Main);
    }

    [Fact]
    public void ACopyOfAListMemberOfTheSameListTypeIsTheSameListInstance()
    {
        Parcel source = MakeParcel(1);

        Parcel copy = Mapper<Parcel>.MapAll(new List<Parcel> { source })[0];

        Assert.Same(source.Kids, copy.Kids);
        Assert.Same(source.Kids[0], copy.Kids[0]);
    }

    [Fact]
    public void AListMemberMappedToAnArrayMemberKeepsTheElementInstances()
    {
        Parcel parcel = MakeParcel(4);
        parcel.Kids.Add(new Child { Id = 5, Label = "second" });

        Shipment shipment = Mapper<Parcel, Shipment>.MapAll([parcel])[0];

        Assert.Equal(4, shipment.Id);
        Assert.Equal(2, shipment.Kids!.Length);
        Assert.Same(parcel.Kids[0], shipment.Kids[0]);
        Assert.Same(parcel.Kids[1], shipment.Kids[1]);
        Assert.NotSame(parcel.Kids, shipment.Kids);
    }

    [Fact]
    public void StringsAndIntsThroughMapAllComeBackAsEqualValues()
    {
        List<string> words = Mapper<string>.MapAll(new List<string> { "a", "bc", "" });
        List<int> numbers = Mapper<int>.MapAll(new[] { 1, 2, 3 });
        List<int> lazy = Mapper<int>.MapAll(Enumerable.Range(5, 3));

        Assert.Equal(["a", "bc", ""], words);
        Assert.Equal([1, 2, 3], numbers);
        Assert.Equal([5, 6, 7], lazy);
    }

    [Fact]
    public void ARecordMappedToItselfIsANewEqualRecord()
    {
        List<Pin> sources = [new Pin(1, "a"), new Pin(2, "b")];

        List<Pin> copies = Mapper<Pin>.MapAll(sources);

        Assert.Equal(sources, copies);
        Assert.NotSame(sources[0], copies[0]);
        Assert.NotSame(sources[1], copies[1]);
        Assert.Equal(new Pin(1, "a"), Mapper<Pin>.Map(sources[0]));
    }

    [Fact]
    public void AStructMappedToItselfComesBackWithTheSameValues()
    {
        List<Spot> sources = [new Spot { X = 1, Y = 2 }, new Spot { X = 3, Y = 4 }];

        List<Spot> copies = Mapper<Spot>.MapAll(sources);

        Assert.Equal([1, 3], copies.Select(spot => spot.X));
        Assert.Equal([2, 4], copies.Select(spot => spot.Y));
        Assert.Equal(4, Mapper<Spot>.Map(sources[1]).Y);
    }

    [Fact]
    public void AListOfADerivedClassDeclaredAsTheBaseComesBackAsBaseObjectsWithTheBaseMembers()
    {
        Derived derived = new() { Id = 1, Name = "d", Extra = "lost" };
        Base plain = new() { Id = 2, Name = "b" };
        List<Base> sources = [derived, plain];

        List<Base> copies = Mapper<Base>.MapAll(sources);

        Assert.Equal(2, copies.Count);
        Assert.NotSame(derived, copies[0]);
        Assert.NotSame(plain, copies[1]);
        Assert.Equal(typeof(Base), copies[0].GetType());
        Assert.Equal(typeof(Base), copies[1].GetType());
        Assert.Equal((1, "d"), (copies[0].Id, copies[0].Name));
        Assert.Equal((2, "b"), (copies[1].Id, copies[1].Name));
    }

    // ---- B: filling an existing object from a row or a reader ----

    [Fact]
    public void FillingFromADataRowSetsMembersAndReturnsTheSameInstance()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(3, "Anvil", 22.5, "x");
        Gadget gadget = new();

        Gadget returned = Mapper<Gadget>.Map(table.Rows[0], gadget);

        Assert.Same(gadget, returned);
        Assert.Equal(3, gadget.Id);
        Assert.Equal("Anvil", gadget.Name);
        Assert.Equal(22.5, gadget.Weight);
        Assert.Equal("no sku", gadget.Sku);
    }

    [Fact]
    public void FillingFromADataRowKeepsAMemberWhoseColumnIsNull()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(3, DBNull.Value, DBNull.Value, "x");
        Gadget gadget = new() { Name = "before", Weight = 9.5 };

        Mapper<Gadget>.Map(table.Rows[0], gadget);

        Assert.Equal(3, gadget.Id);
        Assert.Equal("before", gadget.Name);
        Assert.Equal(9.5, gadget.Weight);
    }

    [Fact]
    public void FillingFromADataRowKeepsAMemberWithNoColumn()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(3, "Anvil", 22.5, "x");
        Gadget gadget = new() { FullName = "kept", Count = 11, Kind = GadgetKind.Book, Stock = 6 };

        Mapper<Gadget>.Map(table.Rows[0], gadget);

        Assert.Equal("kept", gadget.FullName);
        Assert.Equal(11, gadget.Count);
        Assert.Equal(GadgetKind.Book, gadget.Kind);
        Assert.Equal(6, gadget.Stock);
        Assert.Equal("no sku", gadget.Sku);
    }

    [Fact]
    public void FillingFromADataRowIgnoresAColumnWithNoMember()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("NoSuchMember", typeof(string));
        table.Rows.Add(8, "ignored");
        Gadget gadget = new();

        Mapper<Gadget>.Map(table.Rows[0], gadget);

        Assert.Equal(8, gadget.Id);
        Assert.Equal("unnamed", gadget.Name);
    }

    [Fact]
    public void FillingFromASqliteReaderSetsTheRowItIsOn()
    {
        using SqliteDataReader reader = FirstRow(GadgetSql);
        Gadget gadget = new();

        Gadget returned = Mapper<Gadget>.Map(reader, gadget);

        Assert.Same(gadget, returned);
        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromAReaderTakesTheRowItIsOnNotTheFirst()
    {
        using SqliteDataReader reader = Read("select 1 as Id, 'a' as Name union all select 2, 'b'");
        Assert.True(reader.Read());
        Assert.True(reader.Read());
        Gadget gadget = new();

        Mapper<Gadget>.Map(reader, gadget);

        Assert.Equal((2, "b"), (gadget.Id, gadget.Name));
    }

    [Fact]
    public void FillingFromAReaderDeclaredAsDbDataReaderSetsTheRowItIsOn()
    {
        using SqliteDataReader inner = FirstRow(GadgetSql);
        DbDataReader reader = inner;
        Gadget gadget = new();

        Mapper<Gadget>.Map(reader, gadget);

        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromAReaderDeclaredAsIDataReaderSetsTheRowItIsOn()
    {
        using SqliteDataReader inner = FirstRow(GadgetSql);
        IDataReader reader = inner;
        Gadget gadget = new();

        Mapper<Gadget>.Map(reader, gadget);

        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromAReaderDeclaredAsIDataRecordSetsTheRowItIsOn()
    {
        using SqliteDataReader inner = FirstRow(GadgetSql);
        IDataRecord record = inner;
        Gadget gadget = new();

        Mapper<Gadget>.Map(record, gadget);

        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromAReaderThatIsNotADbDataReaderSetsTheRowItIsOn()
    {
        using SqliteDataReader inner = FirstRow(GadgetSql);
        IDataReader plain = new PlainReader(inner);
        Gadget gadget = new();

        Gadget returned = Mapper<Gadget>.Map(plain, gadget);

        Assert.Same(gadget, returned);
        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromAReaderThatIsNotADbDataReaderDeclaredAsItsOwnClassSetsTheRowItIsOn()
    {
        using SqliteDataReader inner = FirstRow(GadgetSql);
        PlainReader plain = new(inner);
        Gadget gadget = new();

        Mapper<Gadget>.Map(plain, gadget);

        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromARecordThatIsAStructSetsItsMembers()
    {
        OneRow row = new(7, "g");
        Gadget gadget = new();

        Gadget returned = Mapper<Gadget>.Map(row, gadget);

        Assert.Same(gadget, returned);
        Assert.Equal((7, "g"), (gadget.Id, gadget.Name));
        Assert.Equal(-1, gadget.Weight);
    }

    [Fact]
    public void FillingFromADataRowDeclaredAsObjectSetsMembersAndKeepsTheOthers()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(3, DBNull.Value, 22.5, "x");
        object row = table.Rows[0];
        Gadget gadget = new() { Name = "before" };

        Gadget returned = Mapper<Gadget>.Map(row, gadget);

        Assert.Same(gadget, returned);
        Assert.Equal(3, gadget.Id);
        Assert.Equal("before", gadget.Name);
        Assert.Equal(22.5, gadget.Weight);
    }

    [Fact]
    public void FillingFromAReaderDeclaredAsObjectSetsTheRowItIsOn()
    {
        using SqliteDataReader inner = FirstRow(GadgetSql);
        object reader = inner;
        Gadget gadget = new();

        Gadget returned = Mapper<Gadget>.Map(reader, gadget);

        Assert.Same(gadget, returned);
        AssertFilledFromGadgetSql(gadget);
    }

    [Fact]
    public void FillingFromANullObjectLeavesTheTargetAsItIs()
    {
        Gadget gadget = new() { Id = 4 };

        Gadget returned = Mapper<Gadget>.Map((object?)null, gadget);

        Assert.Same(gadget, returned);
        Assert.Equal(4, gadget.Id);
        Assert.Equal("unnamed", gadget.Name);
    }

    [Fact]
    public void FillingUsesTheNameRulesOfCreating()
    {
        using SqliteDataReader reader = FirstRow("""
            select 9 as id, 'S-1' as CODE, 'Ada L' as full_NAME, 4 as "COUNT", 'book' as kind, 8 as STOCK
            """);
        Gadget gadget = new();

        Mapper<Gadget>.Map(reader, gadget);

        Assert.Equal(9, gadget.Id);
        Assert.Equal("S-1", gadget.Sku);
        Assert.Equal("Ada L", gadget.FullName);
        Assert.Equal(4, gadget.Count);
        Assert.Equal(GadgetKind.Book, gadget.Kind);
        Assert.Equal(8, gadget.Stock);
    }

    [Fact]
    public void ASourceNameOnAMemberPicksTheColumnWhenFillingFromADataRow()
    {
        DataTable table = new();
        table.Columns.Add("code", typeof(string));
        table.Columns.Add("Sku", typeof(string));
        table.Rows.Add("from code", "from own name");
        Gadget gadget = new();

        Mapper<Gadget>.Map(table.Rows[0], gadget);

        Assert.Equal("from code", gadget.Sku);
    }

    [Fact]
    public void ANumberFillsANullableMemberAndANullColumnLeavesItAlone()
    {
        using SqliteDataReader numbers = FirstRow("select 5 as Stock, null as Kind");
        using SqliteDataReader kinds = FirstRow("select null as Stock, 'tool' as Kind");
        Gadget gadget = new() { Kind = GadgetKind.Book };

        Mapper<Gadget>.Map(numbers, gadget);
        Assert.Equal(5, gadget.Stock);
        Assert.Equal(GadgetKind.Book, gadget.Kind);

        Mapper<Gadget>.Map(kinds, gadget);
        Assert.Equal(5, gadget.Stock);
        Assert.Equal(GadgetKind.Tool, gadget.Kind);
    }

    [Fact]
    public void TwoResultsWithDifferentColumnOrderFillTheSameTargetTypeInterleaved()
    {
        string first = "select 1 as Id, 'a' as Name";
        string second = "select 'b' as Name, 2.5 as Weight, 2 as Id";
        using SqliteDataReader a1 = FirstRow(first);
        using SqliteDataReader b1 = FirstRow(second);
        using SqliteDataReader a2 = FirstRow("select 10 as Id, 'c' as Name");
        using SqliteDataReader b2 = FirstRow("select 'd' as Name, 7.5 as Weight, 20 as Id");
        Gadget ga1 = new();
        Gadget gb1 = new();
        Gadget ga2 = new();
        Gadget gb2 = new();

        Mapper<Gadget>.Map(a1, ga1);
        Mapper<Gadget>.Map(b1, gb1);
        Mapper<Gadget>.Map(a2, ga2);
        Mapper<Gadget>.Map(b2, gb2);

        Assert.Equal((1, "a", -1.0), (ga1.Id, ga1.Name, ga1.Weight));
        Assert.Equal((2, "b", 2.5), (gb1.Id, gb1.Name, gb1.Weight));
        Assert.Equal((10, "c", -1.0), (ga2.Id, ga2.Name, ga2.Weight));
        Assert.Equal((20, "d", 7.5), (gb2.Id, gb2.Name, gb2.Weight));
    }

    [Fact]
    public void TwoTablesWithDifferentColumnOrderFillTheSameTargetTypeInterleaved()
    {
        DataTable first = new();
        first.Columns.Add("Id", typeof(int));
        first.Columns.Add("Name", typeof(string));
        first.Rows.Add(1, "a");
        first.Rows.Add(3, "e");
        DataTable second = new();
        second.Columns.Add("Name", typeof(string));
        second.Columns.Add("Weight", typeof(double));
        second.Columns.Add("Id", typeof(int));
        second.Rows.Add("b", 2.5, 2);
        second.Rows.Add("f", 4.5, 4);
        Gadget[] gadgets = [new(), new(), new(), new()];

        Mapper<Gadget>.Map(first.Rows[0], gadgets[0]);
        Mapper<Gadget>.Map(second.Rows[0], gadgets[1]);
        Mapper<Gadget>.Map(first.Rows[1], gadgets[2]);
        Mapper<Gadget>.Map(second.Rows[1], gadgets[3]);

        Assert.Equal([1, 2, 3, 4], gadgets.Select(gadget => gadget.Id));
        Assert.Equal(["a", "b", "e", "f"], gadgets.Select(gadget => gadget.Name));
        Assert.Equal([-1.0, 2.5, -1.0, 4.5], gadgets.Select(gadget => gadget.Weight));
    }

    [Fact]
    public void FillingTwiceOverwritesWhatTheFirstSetAndKeepsMembersWhoseColumnIsNull()
    {
        using SqliteDataReader reader = Read("select 1 as Id, 'a' as Name, 2.5 as Weight union all select 2, null, 7.5");
        Gadget gadget = new();

        Assert.True(reader.Read());
        Mapper<Gadget>.Map(reader, gadget);
        Assert.Equal((1, "a", 2.5), (gadget.Id, gadget.Name, gadget.Weight));

        Assert.True(reader.Read());
        Mapper<Gadget>.Map(reader, gadget);
        Assert.Equal((2, "a", 7.5), (gadget.Id, gadget.Name, gadget.Weight));
    }

    [Fact]
    public void FillingFromRowsOfOneTableTwiceOverwritesAndKeepsMembersWhoseColumnIsNull()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(1, "a", 2.5, "x");
        table.Rows.Add(2, DBNull.Value, 7.5, "y");
        Gadget gadget = new();

        Mapper<Gadget>.Map(table.Rows[0], gadget);
        Mapper<Gadget>.Map(table.Rows[1], gadget);

        Assert.Equal((2, "a", 7.5), (gadget.Id, gadget.Name, gadget.Weight));
    }

    // For rows a nested object is made when the first of its columns that is not null
    // turns up, unless the object being filled already holds one: that one is filled.

    [Fact]
    public void FillingANestedMemberThatWasNullBuildsItFromThePrefixedColumns()
    {
        using SqliteDataReader reader = FirstRow("select 1 as Id, 7 as CustomerId, 'Ada' as CustomerName");
        Order order = new();

        Mapper<Order>.Map(reader, order);

        Assert.Equal((1, 7), (order.Id, order.CustomerId));
        Assert.NotNull(order.Customer);
        Assert.Equal("Ada", order.Customer.Name);
        Assert.Equal(0, order.Customer.Id);
    }

    [Fact]
    public void FillingANestedMemberThatWasSetFillsThatObjectInPlace()
    {
        using SqliteDataReader reader = FirstRow("select 1 as Id, 7 as CustomerId, 'Ada' as CustomerName");
        Customer before = new() { Id = 5, Name = "Old" };
        Order order = new() { Customer = before };

        Mapper<Order>.Map(reader, order);

        // CustomerId is the order's own member, so the customer's Id has no column and stays.
        Assert.Same(before, order.Customer);
        Assert.Equal((5, "Ada"), (before.Id, before.Name));
        Assert.Equal(7, order.CustomerId);
    }

    [Fact]
    public void FillingANestedMemberThatWasSetWithNullPrefixedColumnsLeavesTheSameObjectInPlace()
    {
        using SqliteDataReader reader = FirstRow("select 1 as Id, 7 as CustomerId, null as CustomerName");
        Customer before = new() { Id = 5, Name = "Old" };
        Order order = new() { Customer = before };

        Mapper<Order>.Map(reader, order);

        Assert.Equal((1, 7), (order.Id, order.CustomerId));
        Assert.Same(before, order.Customer);
        Assert.Equal((5, "Old"), (before.Id, before.Name));
    }

    [Fact]
    public void FillingANestedMemberThatWasNullWithNullPrefixedColumnsLeavesItNull()
    {
        using SqliteDataReader reader = FirstRow("select 1 as Id, 7 as CustomerId, null as CustomerName");
        Order order = new();

        Mapper<Order>.Map(reader, order);

        Assert.Equal(1, order.Id);
        Assert.Null(order.Customer);
    }

    [Fact]
    public void AColumnThatCannotBeReadSaysWhichColumnAndMemberWhenFilling()
    {
        using SqliteDataReader reader = FirstRow("select 'heavy' as Weight");

        DataException exception = Assert.Throws<DataException>(() => Mapper<Gadget>.Map(reader, new Gadget()));

        Assert.StartsWith("Column 'Weight' (String) could not be read into Gadget.Weight (Double)", exception.Message);
    }

    [Fact]
    public void AColumnThatCannotBeReadSaysWhichColumnAndMemberWhenFillingFromAReaderThatIsNotADbDataReader()
    {
        using SqliteDataReader inner = FirstRow("select 'heavy' as Weight");
        IDataReader plain = new PlainReader(inner);

        DataException exception = Assert.Throws<DataException>(() => Mapper<Gadget>.Map(plain, new Gadget()));

        Assert.StartsWith("Column 'Weight' (String) could not be read into Gadget.Weight (Double)", exception.Message);
    }

    [Fact]
    public void FillingFromADataTableOrItsRowsSaysItHoldsMany()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(1, "a", 2.5, "x");

        Assert.Throws<InvalidOperationException>(() => Mapper<Gadget>.Map(table, new Gadget()));
        Assert.Throws<InvalidOperationException>(() => Mapper<Gadget>.Map(table.Rows, new Gadget()));
    }

    [Fact]
    public void FillingADictionaryTargetFromARowOrAReaderIsAnError()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(1, "a", 2.5, "x");
        using SqliteDataReader reader = FirstRow(GadgetSql);

        Assert.Throws<InvalidOperationException>(
            () => Mapper<Dictionary<string, object?>>.Map(table.Rows[0], new Dictionary<string, object?>()));
        Assert.Throws<InvalidOperationException>(
            () => Mapper<Dictionary<string, object?>>.Map(reader, new Dictionary<string, object?>()));
    }

    [Fact]
    public void FillingATupleAnIntOrAStructFromARowIsAnError()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(1, "a", 2.5, "x");

        Assert.Throws<InvalidOperationException>(() => Mapper<(int, string)>.Map(table.Rows[0], (0, "")));
        Assert.Throws<InvalidOperationException>(() => Mapper<int>.Map(table.Rows[0], 0));
        Assert.Throws<InvalidOperationException>(() => Mapper<Spot>.Map(table.Rows[0], new Spot()));
    }

    [Fact]
    public void FillingATupleAnIntOrAStructFromAReaderIsAnError()
    {
        using SqliteDataReader reader = FirstRow(GadgetSql);

        Assert.Throws<InvalidOperationException>(() => Mapper<(int, string)>.Map(reader, (0, "")));
        Assert.Throws<InvalidOperationException>(() => Mapper<int>.Map(reader, 0));
        Assert.Throws<InvalidOperationException>(() => Mapper<Spot>.Map(reader, new Spot()));
    }

    [Fact]
    public void APairNamingADataRowAndTheTargetFillsLikeTheInferredForm()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(3, DBNull.Value, 22.5, "x");
        Gadget named = new();
        Gadget inferred = new();

        Gadget returned = Mapper<DataRow, Gadget>.Map(table.Rows[0], named);
        Mapper<Gadget>.Map(table.Rows[0], inferred);

        Assert.Same(named, returned);
        Assert.Equal((3, "unnamed", 22.5), (named.Id, named.Name, named.Weight));
        Assert.Equal((inferred.Id, inferred.Name, inferred.Weight), (named.Id, named.Name, named.Weight));
    }

    [Fact]
    public void APairNamingADataRowFillsOnlyOneRowNotATable()
    {
        DataTable table = GadgetTable();
        table.Rows.Add(1, "a", 2.5, "x");

        Assert.Throws<InvalidOperationException>(() => Mapper<DataTable, Gadget>.Map(table, new Gadget()));
    }

    [Fact]
    public void FillingFromAnObjectStillSetsTheMembers()
    {
        Gadget source = new() { Id = 4, Name = "src", Weight = 1.5, Sku = "s", FullName = "f", Count = 2, Kind = GadgetKind.Book, Stock = 3 };
        Gadget target = new();

        Gadget returned = Mapper<Gadget>.Map(source, target);

        Assert.Same(target, returned);
        Assert.Equal((4, "src", 1.5, "s"), (target.Id, target.Name, target.Weight, target.Sku));
        Assert.Equal(("f", 2, GadgetKind.Book, 3), (target.FullName, target.Count, target.Kind, target.Stock));
    }

    [Fact]
    public void FillingFromADictionaryStillSetsTheMembers()
    {
        Dictionary<string, object?> source = new() { ["Id"] = 4, ["Name"] = "dict", ["Weight"] = 1.5 };
        Gadget target = new();

        Gadget returned = Mapper<Gadget>.Map(source, target);

        Assert.Same(target, returned);
        Assert.Equal((4, "dict", 1.5), (target.Id, target.Name, target.Weight));
    }

    /// <summary>A record that is a struct: nothing can be cast to a function of it, so it gets one of its own.</summary>
    private readonly struct OneRow(int id, string name) : IDataRecord
    {
        public int FieldCount => 2;

        public object this[int i] => GetValue(i);

        public object this[string name] => GetValue(GetOrdinal(name));

        public string GetName(int i) => i == 0 ? "Id" : "Name";

        public Type GetFieldType(int i) => i == 0 ? typeof(int) : typeof(string);

        public object GetValue(int i) => i == 0 ? id : name;

        public int GetOrdinal(string column) => column == "Id" ? 0 : 1;

        public bool IsDBNull(int i) => false;

        public int GetInt32(int i) => id;

        public string GetString(int i) => name;

        public string GetDataTypeName(int i) => GetFieldType(i).Name;

        public int GetValues(object[] values)
        {
            values[0] = id;
            values[1] = name;
            return 2;
        }

        public bool GetBoolean(int i) => throw new NotSupportedException();

        public byte GetByte(int i) => throw new NotSupportedException();

        public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length) => throw new NotSupportedException();

        public char GetChar(int i) => throw new NotSupportedException();

        public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length) => throw new NotSupportedException();

        public IDataReader GetData(int i) => throw new NotSupportedException();

        public DateTime GetDateTime(int i) => throw new NotSupportedException();

        public decimal GetDecimal(int i) => throw new NotSupportedException();

        public double GetDouble(int i) => throw new NotSupportedException();

        public float GetFloat(int i) => throw new NotSupportedException();

        public Guid GetGuid(int i) => throw new NotSupportedException();

        public short GetInt16(int i) => throw new NotSupportedException();

        public long GetInt64(int i) => id;
    }

    /// <summary>A reader that is not a <see cref="DbDataReader"/>, over a real one.</summary>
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

    private abstract class Animal
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private sealed class Dog : Animal;

    private sealed class Service(string endpoint)
    {
        public string Endpoint { get; } = endpoint;

        public int Id { get; set; }
    }

    [Fact]
    public void ATargetThatCannotBeBuiltCanStillBeFilled()
    {
        using SqliteDataReader reader = FirstRow("select 4 as Id, 'Rex' as Name");
        Animal animal = new Dog();
        Service service = new("local");

        Mapper<Animal>.Map(reader, animal);
        Mapper<Service>.Map(reader, service);

        Assert.Equal((4, "Rex"), (animal.Id, animal.Name));
        Assert.Equal((4, "local"), (service.Id, service.Endpoint));
    }

    [Fact]
    public void FillingNothingSaysSo()
    {
        using SqliteDataReader reader = FirstRow("select 4 as Id, 'Rex' as Name");
        DataTable table = GadgetTable();
        table.Rows.Add(1, "a", 2.5, "x");

        Assert.Throws<ArgumentNullException>(() => Mapper<Gadget>.Map(reader, null!));
        Assert.Throws<ArgumentNullException>(() => Mapper<Gadget>.Map(table.Rows[0], null!));
        Assert.Throws<ArgumentNullException>(() => Mapper<Gadget>.Map(new Gadget(), null!));
        Assert.Throws<ArgumentNullException>(() => Mapper<Gadget>.Map((object)new Gadget(), null!));
    }

    private sealed class Region
    {
        public string? Name { get; set; }
    }

    private sealed class Address
    {
        public string? City { get; set; }

        public Region? Region { get; set; }
    }

    private sealed class Site
    {
        public int Id { get; set; }

        public Address? Address { get; set; }
    }

    [Fact]
    public void FillingReachesAnObjectTwoLevelsDownInPlace()
    {
        using SqliteDataReader reader = FirstRow("select 1 as Id, 'Bergen' as AddressCity, 'Vestland' as AddressRegionName");
        Region region = new() { Name = "before" };
        Address address = new() { City = "before", Region = region };
        Site site = new() { Address = address };

        Mapper<Site>.Map(reader, site);

        Assert.Same(address, site.Address);
        Assert.Same(region, site.Address!.Region);
        Assert.Equal(("Bergen", "Vestland"), (address.City, region.Name));
    }

    [Fact]
    public void FillingBuildsWhatIsMissingTwoLevelsDown()
    {
        using SqliteDataReader reader = FirstRow("select 1 as Id, 'Vestland' as AddressRegionName");
        Address address = new() { City = "kept" };
        Site site = new() { Address = address };
        Site empty = new();

        Mapper<Site>.Map(reader, site);
        Mapper<Site>.Map(reader, empty);

        Assert.Same(address, site.Address);
        Assert.Equal(("kept", "Vestland"), (address.City, address.Region!.Name));
        Assert.Equal((null, "Vestland"), (empty.Address!.City, empty.Address.Region!.Name));
    }

    private interface IShape
    {
        int Sides { get; set; }
    }

    private sealed class Polygon : IShape
    {
        public int Sides { get; set; }
    }

    [Fact]
    public void WhatCannotBeBuiltCannotBeMappedToItself()
    {
        List<IShape> shapes = [new Polygon { Sides = 3 }];
        List<Animal> animals = [new Dog { Id = 1 }];

        Assert.Throws<InvalidOperationException>(() => Mapper<IShape>.Map(shapes[0]));
        Assert.Throws<InvalidOperationException>(() => Mapper<IShape>.MapAll(shapes));
        Assert.Throws<InvalidOperationException>(() => Mapper<Animal>.MapAll(animals));
    }

    [Fact]
    public void ObjectsMappedToObjectAreThemselves()
    {
        object plain = new();
        Polygon polygon = new() { Sides = 4 };
        List<object> things = [plain, polygon, "text", 5];

        List<object> mapped = Mapper<object>.MapAll(things);

        Assert.NotSame(things, mapped);
        Assert.Same(plain, mapped[0]);
        Assert.Same(polygon, mapped[1]);
        Assert.Equal(("text", 5), (mapped[2], mapped[3]));
        Assert.Same(plain, Mapper<object>.Map(plain));
    }

    [Fact]
    public void AStructThatKeepsItsStateToItselfIsAssigned()
    {
        System.Numerics.BigInteger big = System.Numerics.BigInteger.Pow(10, 30);
        DateTimeOffset moment = new(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal(big, Mapper<System.Numerics.BigInteger>.Map(big));
        Assert.Equal([big, big], Mapper<System.Numerics.BigInteger>.MapAll(new[] { big, big }));
        Assert.Equal(moment, Mapper<DateTimeOffset>.Map(moment));
    }

    private sealed class Node
    {
        public int Id { get; set; }

        public Node? Next { get; set; }
    }

    private sealed class NodeDto
    {
        public int Id { get; set; }

        public NodeDto? Next { get; set; }
    }

    [Fact]
    public void WithPreservedReferencesOneMapAllMakesOneTargetPerSource()
    {
        Mapper<Node, NodeDto>.Configure(map => map.PreserveReferences());
        Node shared = new() { Id = 9 };
        Node first = new() { Id = 1, Next = shared };
        Node second = new() { Id = 2, Next = shared };

        List<NodeDto> mapped = Mapper<NodeDto>.MapAll(new List<Node> { first, second, first });

        Assert.Same(mapped[0], mapped[2]);
        Assert.Same(mapped[0].Next, mapped[1].Next);
        Assert.Equal(9, mapped[1].Next!.Id);

        // The next call starts afresh.
        Assert.NotSame(mapped[0], Mapper<NodeDto>.MapAll(new List<Node> { first })[0]);
    }
}
