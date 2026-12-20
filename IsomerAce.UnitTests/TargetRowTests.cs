using IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Collections;
using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.Json;

namespace IsomerAce.UnitTests;

/// <summary>Rows, tables, readers and records written through a target: what they hold is only known from the item.</summary>
public sealed class TargetRowTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public TargetRowTests()
    {
        _connection.Open();
        Execute("create table Item (Id integer, Name text, Price real, Note text)");
        Execute("insert into Item values (1, 'Anvil', 2.5, null), (2, null, 4, 'x'), (3, 'Rope', 0.5, 'y,z')");
        Execute("create table Tag (Code text, Level integer)");
        Execute("insert into Tag values ('a', 1)");
    }

    public void Dispose() => _connection.Dispose();

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private SqliteDataReader Query(string sql)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private static DataTable Table(params (int Id, string? Name)[] rows)
    {
        DataTable table = new("T");
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));

        foreach ((int id, string? name) in rows)
        {
            table.Rows.Add(id, name is null ? DBNull.Value : name);
        }

        return table;
    }

    private static DataTable Other()
    {
        DataTable table = new("O");
        table.Columns.Add("Code", typeof(string));
        table.Columns.Add("Level", typeof(long));
        table.Rows.Add("a", 1L);
        return table;
    }

    private sealed class Person
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private sealed class Holder
    {
        public int Id { get; set; }

        public DataRow? Row { get; set; }
    }

    // ---- DataRow, DataTable, DataRowCollection ----

    [Fact]
    public void ARowIsWrittenAsAnItem()
    {
        using DataTable table = Table((1, "a"));

        Assert.Equal("""{"Id":1,"Name":"a"}""", new JsonTarget().Json(table.Rows[0]));
    }

    [Fact]
    public void ANullColumnOfARowIsTheNullPut()
    {
        using DataTable table = Table((2, null));

        Assert.Equal("""{"Id":2,"Name":null}""", new JsonTarget().Json(table.Rows[0]));
        Assert.Equal("2,\n", new CsvTarget().Lines(table.Rows[0]));
    }

    [Fact]
    public void ANullRowIsTheNullElement()
    {
        Assert.Equal("null", new JsonTarget().Json<DataRow?>(null));
    }

    [Fact]
    public void ATableIsWrittenAsACollectionOfItsRows()
    {
        using DataTable table = Table((1, "a"), (2, null));

        Assert.Equal("""[{"Id":1,"Name":"a"},{"Id":2,"Name":null}]""", new JsonTarget().JsonAll(table));
    }

    [Fact]
    public void ATableWithoutRowsIsAnEmptyCollection()
    {
        using DataTable table = Table();

        Assert.Equal("[]", new JsonTarget().JsonAll(table));
        Assert.Equal("[]", new JsonTarget().JsonAll(table.Rows));
    }

    [Fact]
    public void TheRowsOfATableAreWrittenAsTheTableIs()
    {
        using DataTable table = Table((1, "a"), (2, "b"));
        JsonTarget target = new();

        Assert.Equal(target.JsonAll(table), target.JsonAll(table.Rows));
    }

    [Fact]
    public void RowsInASequenceAreWrittenAsACollectionOfRows()
    {
        using DataTable table = Table((1, "a"), (2, "b"));
        List<DataRow> rows = [.. table.Rows.Cast<DataRow>()];
        JsonTarget target = new();
        string expected = """[{"Id":1,"Name":"a"},{"Id":2,"Name":"b"}]""";

        Assert.Equal(expected, target.JsonAll(rows));
        Assert.Equal(expected, target.JsonAll(rows.ToArray()));
        Assert.Equal(expected, target.JsonAll<IEnumerable<DataRow>>(rows.Where(row => true)));
        Assert.Equal(expected, target.Json(rows));
    }

    [Fact]
    public void RowsOfDifferentTablesAreEachWrittenAsTheirTableIs()
    {
        using DataTable first = Table((1, "a"));
        using DataTable second = Other();
        List<DataRow> rows = [first.Rows[0], second.Rows[0], first.Rows[0]];

        Assert.Equal(
            """[{"Id":1,"Name":"a"},{"Code":"a","Level":1},{"Id":1,"Name":"a"}]""",
            new JsonTarget().JsonAll(rows));
    }

    [Fact]
    public void ATableAndARowOfTheSameShapeShareTheMethod()
    {
        using DataTable first = Table((1, "a"));
        using DataTable second = Table((5, "e"));
        JsonTarget target = new();

        Assert.Equal("""{"Id":1,"Name":"a"}""", target.Json(first.Rows[0]));
        Assert.Equal("""{"Id":5,"Name":"e"}""", target.Json(second.Rows[0]));
        Assert.Same(target.For(first.Rows[0]).Method, target.For(second.Rows[0]).Method);
    }

    [Fact]
    public void ARowOfACsvTargetIsALine()
    {
        using DataTable table = Table((1, "a,b"), (2, null));
        CsvTarget target = new();

        Assert.Equal("1,\"a,b\"\n2,\n", target.LinesOfAll(table));
    }

    [Fact]
    public void ATableIsOneItemToWriteAndManyToWriteAll()
    {
        using DataTable table = Table((1, "a"));
        JsonTarget target = new();

        Assert.Equal("A DataTable holds many items. Use WriteAll.", Assert.Throws<InvalidOperationException>(() => target.Json(table)).Message);
        Assert.Equal("A DataRow is one item. Use Write.", Assert.Throws<InvalidOperationException>(() => target.JsonAll(table.Rows[0])).Message);
        Assert.Equal("A DataRowCollection holds many items. Use WriteAll.", Assert.Throws<InvalidOperationException>(() => target.Json(table.Rows)).Message);
    }

    [Fact]
    public void AColumnNoPutTakesIsNamedInTheError()
    {
        using DataTable table = new();
        table.Columns.Add("Flag", typeof(bool));
        table.Rows.Add(true);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new ChosenTarget("int").Text(table.Rows[0]));

        Assert.Equal(
            "Column 'Flag' (Boolean) cannot be written by ChosenTarget: it has no Put for Boolean, and none that takes one without loss.",
            error.Message);
    }

    [Fact]
    public void AFailingPutIsReportedWithTheColumn()
    {
        using DataTable table = Table((1, "boom"));
        FailingTarget target = new();

        DataException error = Assert.Throws<DataException>(() => Mapper.Write(table.Rows[0], target.To(new StringBuilder())));

        Assert.Equal("Column 'Name' (String) could not be written as 'Name': no", error.Message);
    }

    private sealed class FailingTarget : Target<StringBuilder, string>
    {
        public FailingTarget()
            : base(name => name)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append(value));
            Put<string>((_, _, _) => throw new InvalidOperationException("no"));
        }
    }

    // ---- readers ----

    [Fact]
    public void ARowOfAReaderIsWrittenAndNullsAreTheNullPut()
    {
        using SqliteDataReader reader = Query("select * from Item order by Id");
        JsonTarget target = new();

        Assert.True(reader.Read());
        Assert.Equal("""{"Id":1,"Name":"Anvil","Price":2.5,"Note":null}""", target.Json(reader));
        Assert.True(reader.Read());
        Assert.Equal("""{"Id":2,"Name":null,"Price":4,"Note":"x"}""", target.Json(reader));
    }

    [Fact]
    public void TheRestOfAReaderIsWrittenAsACollection()
    {
        using SqliteDataReader reader = Query("select * from Item order by Id");
        Assert.True(reader.Read());

        Assert.Equal(
            """[{"Id":2,"Name":null,"Price":4,"Note":"x"},{"Id":3,"Name":"Rope","Price":0.5,"Note":"y,z"}]""",
            new JsonTarget().JsonAll(reader));
        Assert.False(reader.Read());
    }

    [Fact]
    public void AReaderWithoutRowsIsAnEmptyCollection()
    {
        using SqliteDataReader reader = Query("select * from Item where Id > 100");

        Assert.Equal("[]", new JsonTarget().JsonAll(reader));
    }

    [Fact]
    public void TwoResultsOfDifferentShapesAreEachWrittenRight()
    {
        JsonTarget target = new();

        using (SqliteDataReader items = Query("select Id, Name from Item order by Id"))
        {
            Assert.Equal("""[{"Id":1,"Name":"Anvil"},{"Id":2,"Name":null},{"Id":3,"Name":"Rope"}]""", target.JsonAll(items));
        }

        using (SqliteDataReader tags = Query("select * from Tag"))
        {
            Assert.Equal("""[{"Code":"a","Level":1}]""", target.JsonAll(tags));
        }

        using (SqliteDataReader again = Query("select Id, Name from Item where Id = 3"))
        {
            Assert.Equal("""[{"Id":3,"Name":"Rope"}]""", target.JsonAll(again));
        }
    }

    [Fact]
    public void AReaderWithTwoResultsChangesShapeBetweenThem()
    {
        using SqliteDataReader reader = Query("select Id from Item where Id = 1; select Code from Tag");
        JsonTarget target = new();

        Assert.Equal("""[{"Id":1}]""", target.JsonAll(reader));
        Assert.True(reader.NextResult());
        Assert.Equal("""[{"Code":"a"}]""", target.JsonAll(reader));
    }

    [Fact]
    public void AReaderDeclaredAsItsInterfacesIsWrittenAsWell()
    {
        using SqliteDataReader reader = Query("select Id, Name from Item order by Id");
        JsonTarget target = new();
        Assert.True(reader.Read());

        Assert.Equal("""{"Id":1,"Name":"Anvil"}""", target.Json<DbDataReader>(reader));
        Assert.Equal("""{"Id":1,"Name":"Anvil"}""", target.Json<IDataReader>(reader));
        Assert.Equal("""{"Id":1,"Name":"Anvil"}""", target.Json<IDataRecord>(reader));
        Assert.Equal("""[{"Id":2,"Name":null},{"Id":3,"Name":"Rope"}]""", target.JsonAll<IDataReader>(reader));
    }

    [Fact]
    public void ARecordDeclaredOnlyAsARecordIsMovedOnIfItIsAReader()
    {
        using SqliteDataReader reader = Query("select Id from Item order by Id");
        JsonTarget target = new();

        Assert.Equal("""[{"Id":1},{"Id":2},{"Id":3}]""", target.JsonAll<IDataRecord>(reader));
    }

    [Fact]
    public void ADataTableReaderIsWrittenThroughTheInterface()
    {
        using DataTable table = Table((1, "a"), (2, null));
        using DataTableReader reader = table.CreateDataReader();
        JsonTarget target = new();

        Assert.True(reader.Read());
        Assert.Equal("""{"Id":1,"Name":"a"}""", target.Json(reader));
        Assert.Equal("""[{"Id":2,"Name":null}]""", target.JsonAll(reader));
    }

    [Fact]
    public void ACsvFileIsWrittenAsJson()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes("A,B\n1,x\n,\"y,z\"\n"));
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal("""[{"A":"1","B":"x"},{"A":null,"B":"y,z"}]""", new JsonTarget().JsonAll(csv));
    }

    [Fact]
    public void ACsvFileIsWrittenAsCsv()
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes("A,B\n1,x\n,\"y,z\"\n"));
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal("1,x\n,\"y,z\"\n", new CsvTarget().LinesOfAll(csv));
    }

    /// <summary>A record that is a struct and not a reader.</summary>
    private readonly struct OneRow(int id, string? name) : IDataRecord
    {
        public int FieldCount => 2;

        public object this[int i] => GetValue(i);

        public object this[string column] => GetValue(GetOrdinal(column));

        public string GetName(int i) => i == 0 ? "Id" : "Name";

        public Type GetFieldType(int i) => i == 0 ? typeof(int) : typeof(string);

        public object GetValue(int i) => i == 0 ? id : (object?)name ?? DBNull.Value;

        public int GetOrdinal(string column) => column == "Id" ? 0 : 1;

        public bool IsDBNull(int i) => i == 1 && name is null;

        public int GetInt32(int i) => id;

        public string GetString(int i) => name!;

        public string GetDataTypeName(int i) => GetFieldType(i).Name;

        public int GetValues(object[] values) => throw new NotSupportedException();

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

        public long GetInt64(int i) => throw new NotSupportedException();
    }

    [Fact]
    public void ARecordThatIsNotAReaderIsOneItem()
    {
        JsonTarget target = new();

        Assert.Equal("""{"Id":7,"Name":"g"}""", target.Json(new OneRow(7, "g")));
        Assert.Equal("""{"Id":8,"Name":null}""", target.Json<IDataRecord>(new OneRow(8, null)));
        Assert.Equal("""[{"Id":7,"Name":"g"},{"Id":8,"Name":null}]""", target.JsonAll(new List<OneRow> { new(7, "g"), new(8, null) }));
        Assert.Equal("A data record that is not a reader is one item. Use Write.", Assert.Throws<InvalidOperationException>(() => target.JsonAll<IDataRecord>(new OneRow(1, "a"))).Message);
    }

    // ---- Names, Unwritten, For ----

    [Fact]
    public void TheNamesOfAReaderAreItsColumns()
    {
        using SqliteDataReader reader = Query("select Id, Name as Title from Item");
        JsonTarget target = new();

        Assert.Equal(["Id", "Title"], target.Names(reader));
        Assert.Empty(target.Unwritten(reader));
        Assert.Equal(["Id", "Title"], target.Names<DbDataReader>(reader));
    }

    [Fact]
    public void TheNamesOfARowAndATableAreTheColumns()
    {
        using DataTable table = Table((1, "a"));
        JsonTarget target = new();

        Assert.Equal(["Id", "Name"], target.Names(table.Rows[0]));
        Assert.Equal(["Id", "Name"], target.Names(table));
        Assert.Equal(["Id", "Name"], target.Names(table.Rows));
        Assert.Equal(["Id", "Name"], target.Names(new OneRow(1, "a")));
        Assert.Empty(target.Names(table.Rows.Cast<DataRow>().ToList()));
    }

    [Fact]
    public void TheNamesOfARowCollectionWithoutRowsAreNotKnown()
    {
        using DataTable table = Table();

        Assert.Throws<InvalidOperationException>(() => new JsonTarget().Names(table.Rows));
        Assert.Equal(["Id", "Name"], new JsonTarget().Names(table));
    }

    [Fact]
    public void ColumnsATargetCannotWriteAreUnwritten()
    {
        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Image", typeof(byte[]));
        table.Rows.Add(1, new byte[] { 1 });
        JsonTarget target = new(leaves: JsonLeaves.Collection);

        Assert.Equal(["Id"], target.Names(table.Rows[0]));
        Assert.Equal(["Image"], target.Unwritten(table.Rows[0]));
        Assert.Equal("""{"Id":1}""", target.Json(table.Rows[0]));
    }

    [Fact]
    public void WhatARowHoldsIsOnlyKnownFromAnItem()
    {
        JsonTarget target = new();

        Assert.Throws<InvalidOperationException>(() => target.Names<DataRow>());
        Assert.Throws<InvalidOperationException>(() => target.Unwritten<DbDataReader>());
        Assert.Throws<InvalidOperationException>(() => target.Names<object>());
        Assert.Throws<ArgumentNullException>(() => target.Names<DataRow>(null!));
    }

    [Fact]
    public void TheMessageForAShapeThatIsOnlyKnownFromAnItemNamesTheTypeAsItIs()
    {
        JsonTarget target = new();

        Assert.Equal(
            "What a value of type Object writes is only known from an item. Pass one: Names(item), Unwritten(item).",
            Assert.Throws<InvalidOperationException>(() => target.Names<object>()).Message);
        Assert.Equal(
            "What a value of type IDataRecord writes is only known from an item. Pass one: Names(item), Unwritten(item).",
            Assert.Throws<InvalidOperationException>(() => target.Unwritten<IDataRecord>()).Message);
    }

    [Fact]
    public void AMethodForAReaderIsLookedUpOnceForTheShape()
    {
        using SqliteDataReader reader = Query("select Id, Name from Item order by Id");
        JsonTarget target = new();
        Action<SqliteDataReader, System.Text.Json.Utf8JsonWriter> write = target.For(reader);
        StringBuilder text = new();

        while (reader.Read())
        {
            text.Append(JsonTarget.Text(writer => write(reader, writer)));
        }

        Assert.Equal("""{"Id":1,"Name":"Anvil"}{"Id":2,"Name":null}{"Id":3,"Name":"Rope"}""", text.ToString());
    }

    [Fact]
    public void AMethodForARowSerializesAnyRowOfItsShape()
    {
        using DataTable first = Table((1, "a"));
        using DataTable second = Table((9, "z"));
        JsonTarget target = new();
        Action<DataRow, System.Text.Json.Utf8JsonWriter> write = target.For(first.Rows[0]);

        Assert.Equal("""{"Id":9,"Name":"z"}""", JsonTarget.Text(writer => write(second.Rows[0], writer)));
    }

    [Fact]
    public void AMethodForAWholeTableIsNotThere()
    {
        using DataTable table = Table((1, "a"));

        Assert.Throws<InvalidOperationException>(() => new JsonTarget().For(table));
        Assert.Throws<InvalidOperationException>(() => new JsonTarget().For(table.Rows));
        Assert.Throws<InvalidOperationException>(() => new JsonTarget().For<DataTable>());
    }

    [Fact]
    public void AMethodForARowWithoutASampleLooksTheShapeUpOnEachCall()
    {
        using DataTable first = Table((1, "a"));
        using DataTable second = Other();
        Action<DataRow, System.Text.Json.Utf8JsonWriter> write = new JsonTarget().For<DataRow>();

        Assert.Equal("""{"Id":1,"Name":"a"}""", JsonTarget.Text(writer => write(first.Rows[0], writer)));
        Assert.Equal("""{"Code":"a","Level":1}""", JsonTarget.Text(writer => write(second.Rows[0], writer)));
    }

    // ---- an item declared as object ----

    [Fact]
    public void AnItemDeclaredAsObjectIsWrittenAsTheClassItIs()
    {
        using DataTable table = Table((1, "a"));
        JsonTarget target = new();

        Assert.Equal("5", target.Json<object>(5));
        Assert.Equal("\"s\"", target.Json<object>("s"));
        Assert.Equal("""{"Id":3,"Name":"p"}""", target.Json<object>(new Person { Id = 3, Name = "p" }));
        Assert.Equal("""{"Id":1,"Name":"a"}""", target.Json<object>(table.Rows[0]));
        Assert.Equal("[1,2]", target.Json<object>(new List<int> { 1, 2 }));
        Assert.Equal("null", target.Json<object?>(null));
        Assert.Equal("null", target.Json<object>(DBNull.Value));
    }

    [Fact]
    public void AnItemDeclaredAsObjectIsWrittenAsTheClassEvenWhereTheTargetPutsObjects()
    {
        Assert.Equal(7, new DictionaryTarget().Made<object>(7));
        Assert.Equal(
            new Dictionary<string, object?> { ["Id"] = 3, ["Name"] = "p" },
            Assert.IsType<Dictionary<string, object?>>(new DictionaryTarget().Made<object>(new Person { Id = 3, Name = "p" })));
    }

    [Fact]
    public void AnObjectThatHoldsManyIsWrittenByWriteAllAsTheClassItIs()
    {
        using DataTable table = Table((1, "a"), (2, "b"));
        JsonTarget target = new();
        string expected = """[{"Id":1,"Name":"a"},{"Id":2,"Name":"b"}]""";

        Assert.Equal(expected, target.JsonAll<object>(table));
        Assert.Equal(expected, target.JsonAll<object>(table.Rows));
        Assert.Equal(expected, target.JsonAll<object>(table.Rows.Cast<DataRow>().ToList()));
        Assert.Equal("[1,2]", target.JsonAll<object>(new[] { 1, 2 }));
        Assert.Equal("[1,\"a\",null]", target.JsonAll<object>(new ArrayList { 1, "a", null }));
    }

    [Fact]
    public void AReaderDeclaredAsObjectIsWrittenAsTheReaderItIs()
    {
        using SqliteDataReader reader = Query("select Id from Item order by Id");
        JsonTarget target = new();
        Assert.True(reader.Read());

        Assert.Equal("""{"Id":1}""", target.Json<object>(reader));
        Assert.Equal("""[{"Id":2},{"Id":3}]""", target.JsonAll<object>(reader));
    }

    [Fact]
    public void ASequenceOfObjectsOfMixedClassesIsWrittenElementByElement()
    {
        using DataTable table = Table((1, "a"));
        using DataTable other = Other();
        using SqliteDataReader reader = Query("select Id from Item order by Id");
        Assert.True(reader.Read());
        JsonTarget target = new();
        List<object> mixed = [table.Rows[0], new Person { Id = 2, Name = "b" }, other.Rows[0], 4, reader];

        Assert.Equal(
            """[{"Id":1,"Name":"a"},{"Id":2,"Name":"b"},{"Code":"a","Level":1},4,{"Id":1}]""",
            target.JsonAll(mixed));
    }

    [Fact]
    public void AnArrayListOfRowsIsWrittenWithoutSayingWhatItHolds()
    {
        using DataTable table = Table((1, "a"), (2, "b"));
        ArrayList rows = [.. table.Rows.Cast<DataRow>()];

        Assert.Equal("""[{"Id":1,"Name":"a"},{"Id":2,"Name":"b"}]""", new JsonTarget().JsonAll<IEnumerable>(rows));
    }

    [Fact]
    public void AMethodForAnObjectIsBoundToTheClassOfTheSample()
    {
        using DataTable table = Table((1, "a"));
        JsonTarget target = new();
        Action<object, System.Text.Json.Utf8JsonWriter> write = target.For<object>(table.Rows[0]);

        Assert.Equal("""{"Id":1,"Name":"a"}""", JsonTarget.Text(writer => write(table.Rows[0], writer)));
        Assert.Equal(["Id", "Name"], target.Names<object>(table.Rows[0]));
        Assert.Equal(["Id", "Name"], target.Names<object>(table));
        Assert.Equal(["Id", "Name"], target.Names<object>(new Person()));
        Assert.Throws<ArgumentNullException>(() => target.For<object>(null!));
    }

    [Fact]
    public void AnObjectThatIsNothingButAnObjectHasNothingToWrite()
    {
        JsonTarget target = new();

        Assert.Equal("null", target.Json(new object()));
        Assert.Throws<InvalidOperationException>(() => target.Names<object>(new object()));
        Assert.Throws<InvalidOperationException>(() => target.JsonAll<object>(new object()));
        Assert.Throws<ArgumentNullException>(() => target.JsonAll<object>(null!));
        Assert.Equal("A Int32 is one item. Use Write.", Assert.Throws<InvalidOperationException>(() => target.JsonAll<object>(5)).Message);
    }

    // ---- rows met inside other things ----

    [Fact]
    public void ARowMemberOfAnObjectIsLeftOutAndListed()
    {
        using DataTable table = Table((1, "a"));
        JsonTarget target = new();

        Assert.Equal("""{"Id":4}""", target.Json(new Holder { Id = 4, Row = table.Rows[0] }));
        Assert.Equal(["Id"], target.Names<Holder>());
        Assert.Equal(["Holder.Row"], target.Unwritten<Holder>());
    }

    [Fact]
    public void ARowInADictionaryIsLeftOutAndListed()
    {
        using DataTable table = Table((1, "a"));
        Dictionary<string, DataRow> rows = new() { ["a"] = table.Rows[0] };
        JsonTarget target = new();

        Assert.Equal("{}", target.Json(rows));
        Assert.Equal(["DataRow"], target.Unwritten<Dictionary<string, DataRow>>());
    }

    private sealed class Anything
    {
        public int Id { get; set; }

        public object? Thing { get; set; }
    }

    [Fact]
    public void ARowFoundInAnObjectMemberIsLeftOutAndTheRestIsWritten()
    {
        using DataTable table = Table((1, "a"));

        Assert.Equal("""{"Id":4,"Thing":null}""", new JsonTarget().Json(new Anything { Id = 4, Thing = null }));
        Assert.Equal("""{"Id":4}""", new JsonTarget().Json(new Anything { Id = 4, Thing = table.Rows[0] }));
    }

    private sealed class Counter : Target<int[], string>
    {
        public Counter()
            : base(name => name)
        {
            Put<int>((total, _, value) => total[0] += value);
            Put<string>((total, _, value) => total[0] += value.Length);
            PutNull((total, _) => total[0]++);
        }
    }

    [Fact]
    public void LookingUpTheShapeOfARowAllocatesNothing()
    {
        // A text column: reading a number out of a row boxes it, which is the row's own cost.
        using DataTable table = new("T");
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add("a");
        DataRow row = table.Rows[0];
        Counter target = new();
        int[] total = [0];
        // An output made for each call is one small object of its own; the lookup is what is measured here.
        Output<long> output = target.To(total);

        // The first calls compile; the last are measured.
        for (int pass = 0; pass < 3; pass++)
        {
            Mapper.Write(row, output);
        }

        // The runtime's count of the bytes of a thread sometimes holds more than the calls made, when other tests run on other
        // threads; it never holds less, so a batch with none shows that none of its calls allocated.
        long smallest = long.MaxValue;

        for (int round = 0; round < 25; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int pass = 0; pass < 200; pass++)
            {
                Mapper.Write(row, output);
            }

            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, smallest);
    }

    [Fact]
    public void ARowInAListOfObjectsInAnObjectIsWritten()
    {
        using DataTable table = Table((1, "a"));
        List<DataRow> rows = [table.Rows[0]];

        Assert.Equal("""{"Rows":[{"Id":1,"Name":"a"}]}""", new JsonTarget().Json(new { Rows = rows }));
    }

    [Fact]
    public void ARowsMemberIsAnObjectOfItsOwn()
    {
        using DataTable table = Table((1, "a"));

        Assert.Equal("""{"Id":1,"Name":"a"}""", new JsonTarget().Json(table.Rows[0]));
        Assert.Equal("""{"Id":1,"Name":"a"}""", new JsonTarget(leaves: JsonLeaves.Nested | JsonLeaves.Collection).Json(table.Rows[0]));
    }

    // ---- the shapes a target keeps ----

    [Fact]
    public void ManyMoreShapesThanAreKeptAreEachWrittenRight()
    {
        JsonTarget target = new();

        for (int i = 0; i < 300; i++)
        {
            using DataTable table = new();
            table.Columns.Add("C" + i, typeof(int));
            table.Rows.Add(i);

            Assert.Equal($"{{\"C{i}\":{i}}}", target.Json(table.Rows[0]));
        }

        using DataTable again = new();
        again.Columns.Add("C0", typeof(int));
        again.Rows.Add(5);
        Assert.Equal("""{"C0":5}""", target.Json(again.Rows[0]));
    }

    [Fact]
    public void ADifferentTypeOfTheSameColumnIsAnotherShape()
    {
        using DataTable integers = new();
        integers.Columns.Add("V", typeof(int));
        integers.Rows.Add(1);
        using DataTable texts = new();
        texts.Columns.Add("V", typeof(string));
        texts.Rows.Add("1");
        JsonTarget target = new();

        Assert.Equal("""{"V":1}""", target.Json(integers.Rows[0]));
        Assert.Equal("""{"V":"1"}""", target.Json(texts.Rows[0]));
    }

    [Fact]
    public void AShapeThatCannotBeWrittenFailsOnEveryTry()
    {
        using DataTable table = new();
        table.Columns.Add("Flag", typeof(bool));
        table.Rows.Add(true);
        ChosenTarget target = new("int");

        Assert.Throws<InvalidOperationException>(() => target.Text(table.Rows[0]));
        Assert.Throws<InvalidOperationException>(() => target.Text(table.Rows[0]));
    }

    [Fact]
    public void ManyThreadsWriteDifferentShapesThroughOneTarget()
    {
        JsonTarget target = new();
        using DataTable first = Table((1, "a"));
        using DataTable second = Other();
        string[] results = new string[64];

        Parallel.For(0, results.Length, i =>
        {
            results[i] = i % 2 == 0
                ? target.Json(first.Rows[0])
                : target.JsonAll(second.Rows);
        });

        for (int i = 0; i < results.Length; i++)
        {
            Assert.Equal(i % 2 == 0 ? """{"Id":1,"Name":"a"}""" : """[{"Code":"a","Level":1}]""", results[i]);
        }
    }

    [Fact]
    public void AColumnOfOnlyNullsIsTheNullPut()
    {
        using SqliteDataReader reader = Query("select Id, Note from Item where Id = 1");

        Assert.Equal("""[{"Id":1,"Note":null}]""", new JsonTarget().JsonAll(reader));
    }

    [Fact]
    public void ARowOfASingleColumnTableIsAnObject()
    {
        using DataTable table = new();
        table.Columns.Add("Only", typeof(int));
        table.Rows.Add(3);

        Assert.Equal("""{"Only":3}""", new JsonTarget().Json(table.Rows[0]));
    }

    [Fact]
    public void ADictionaryTargetMakesDictionariesOfRows()
    {
        using DataTable table = Table((1, "a"), (2, null));

        object? made = new DictionaryTarget().Made<DataRow>(table.Rows[1]);

        Assert.Equal(new Dictionary<string, object?> { ["Id"] = 2, ["Name"] = null }, Assert.IsType<Dictionary<string, object?>>(made));
    }
}
