using System.Collections;
using System.Data;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace IsomerAce.UnitTests;

/// <summary>The edges of <see cref="Mapper{TTarget}"/> worth pinning: declared types, nulls, sequences of rows.</summary>
public class MapperEdgeTests
{
    private class Part
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private class PartDto
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private static DataTable Table(params (int Id, string Name)[] rows)
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        foreach ((int id, string name) in rows)
        {
            table.Rows.Add(id, name);
        }

        return table;
    }

    private static string Names(IEnumerable<PartDto> parts) => string.Join(",", parts.Select(part => $"{part.Id}:{part.Name}"));

    [Fact]
    public void ANullLiteralGivesTheDefault()
    {
        Assert.Null(Mapper<PartDto>.Map((object?)null));
        Assert.Equal(0, Mapper<int>.Map((object?)null));
    }

    [Fact]
    public void MapAllOfNullSaysSo()
    {
        object? nothing = null;
        List<Part>? noList = null;

        Assert.Throws<ArgumentNullException>(() => Mapper<PartDto>.MapAll(nothing!));
        Assert.Throws<ArgumentNullException>(() => Mapper<PartDto>.MapAll(noList!));
    }

    [Fact]
    public void MapOfAListPointsToMapAll()
    {
        List<Part> parts = [new Part { Id = 1, Name = "a" }];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<PartDto>.Map(parts));

        Assert.Equal("List<Part> holds many items. Use MapAll.", error.Message);
    }

    [Fact]
    public void AListMapsToAListAsOneValue()
    {
        List<Part> parts = [new Part { Id = 1, Name = "a" }, new Part { Id = 2, Name = "b" }];

        List<PartDto> mapped = Mapper<List<PartDto>>.Map(parts);

        Assert.Equal("1:a,2:b", Names(mapped));
    }

    [Fact]
    public void MapAllOfADictionaryNamesItReadably()
    {
        Dictionary<string, object?> values = new() { ["Id"] = 1 };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<PartDto>.MapAll(values));

        Assert.Equal("Dictionary<String, Object> is one item. Use Map.", error.Message);
    }

    [Fact]
    public void TheRowsOfATableMapLikeTheTable()
    {
        DataTable table = Table((1, "a"), (2, "b"));

        Assert.Equal("1:a,2:b", Names(Mapper<PartDto>.MapAll(table.Rows)));
        Assert.Empty(Mapper<PartDto>.MapAll(Table().Rows));
    }

    [Fact]
    public void RowsOfDifferentTablesInOneSequenceEachMapByTheirOwnColumns()
    {
        DataTable idFirst = Table((1, "a"), (2, "b"));
        DataTable nameFirst = new();
        nameFirst.Columns.Add("Name", typeof(string));
        nameFirst.Columns.Add("Id", typeof(int));
        nameFirst.Rows.Add("c", 3);

        List<DataRow> rows = [idFirst.Rows[0], nameFirst.Rows[0], idFirst.Rows[1]];

        Assert.Equal("1:a,3:c,2:b", Names(Mapper<PartDto>.MapAll(rows)));
        Assert.Equal("1:a,3:c,2:b", Names(Mapper<PartDto>.MapAll(rows.ToArray())));
        Assert.Equal("1:a,3:c,2:b", Names(Mapper<PartDto>.MapAll(rows.Where(_ => true))));
    }

    [Fact]
    public void ASequenceThatDoesNotSayWhatItHoldsMapsEachElementAsWhatItIs()
    {
        ArrayList mixed = [new Part { Id = 1, Name = "a" }, Table((2, "b")).Rows[0], new Dictionary<string, object?> { ["Id"] = 3, ["Name"] = "c" }];

        Assert.Equal("1:a,2:b,3:c", Names(Mapper<PartDto>.MapAll(mixed)));
    }

    [Fact]
    public void FillingFromATableSaysItHoldsMany()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper<PartDto>.Map(Table((1, "a")), new PartDto()));
        Assert.Throws<InvalidOperationException>(() => Mapper<PartDto>.Map(Table((1, "a")).Rows, new PartDto()));
    }

    [Fact]
    public void AReaderDeclaredAsARecordStillGivesAllItsRows()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select 1 as Id, 'a' as Name union all select 2, 'b'";

        using (SqliteDataReader reader = command.ExecuteReader())
        {
            IDataRecord record = reader;
            Assert.Equal("1:a,2:b", Names(Mapper<PartDto>.MapAll(record)));
        }

        using (SqliteDataReader reader = command.ExecuteReader())
        {
            IDataRecord record = reader;
            Assert.True(reader.Read());
            Func<IDataRecord, PartDto> map = Mapper<PartDto>.For(record);
            Assert.Equal("a", map(record).Name);
            Assert.True(reader.Read());
            Assert.Equal("b", map(record).Name);
            Assert.Equal("b", Mapper<PartDto>.Map(record).Name);
        }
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

    [Fact]
    public void ARecordThatIsAStructMaps()
    {
        OneRow row = new(7, "g");

        Assert.Equal("g", Mapper<PartDto>.Map(row).Name);
        Assert.Equal("7:g,8:h", Names(Mapper<PartDto>.MapAll(new List<OneRow> { row, new(8, "h") })));
        Assert.Throws<InvalidOperationException>(() => Mapper<PartDto>.MapAll(row));
    }

    private class SpecialPart : Part
    {
        public string? Extra { get; set; }
    }

    private class WidePartDto : PartDto
    {
        public string? Extra { get; set; }
    }

    [Fact]
    public void TheDeclaredTypeDecidesWhichMembersAreRead()
    {
        SpecialPart special = new() { Id = 1, Name = "a", Extra = "x" };
        Part declaredAsBase = special;

        Assert.Equal("x", Mapper<WidePartDto>.Map(special).Extra);
        Assert.Null(Mapper<WidePartDto>.Map(declaredAsBase).Extra);
        Assert.Equal("x", Mapper<WidePartDto>.Map((object)declaredAsBase).Extra);
    }

    [Fact]
    public void APairWithARowAsItsSourceHasNothingToConfigureOrInspect()
    {
        Assert.Throws<NotSupportedException>(() => Mapper<DataRow, PartDto>.Configure(map => map.Ignore(part => part.Name)));
        Assert.Throws<NotSupportedException>(() => Mapper<DataRow, PartDto>.UnmappedMembers);
        Assert.Throws<NotSupportedException>(() => Mapper<DataRow, PartDto>.AssertMapped());
        Assert.Throws<NotSupportedException>(() => Mapper<DataRow, PartDto>.Projection);
        Assert.Throws<NotSupportedException>(() => Mapper<object, PartDto>.AssertMapped());

        // It still maps one item, as the inferred form does.
        Assert.Equal("a", Mapper<PartDto>.Map<DataRow>(Table((1, "a")).Rows[0]).Name);
    }

    [Fact]
    public void AMethodForAReaderTakesTheTypeTheReaderIsDeclaredAs()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select 1 as Id, 'a' as Name";
        using SqliteDataReader reader = command.ExecuteReader();
        Assert.True(reader.Read());

        Func<SqliteDataReader, PartDto> forItsClass = Mapper<PartDto>.For(reader);
        Func<System.Data.Common.DbDataReader, PartDto> forAnyReader = Mapper<PartDto>.For((System.Data.Common.DbDataReader)reader);

        Assert.Equal("a", forItsClass(reader).Name);
        Assert.Equal("a", forAnyReader(reader).Name);
    }

    [Fact]
    public void MapAllOfATypedPairSaysWhenItIsGivenNothing()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper<PartDto>.MapAll((object)null!));
    }

    /// <summary>
    /// The fewest bytes this thread allocates over a batch of 200 calls, in 25 batches. The runtime's count of the bytes of a
    /// thread sometimes holds more than the calls made, when other tests run on other threads; it never holds less, so a batch
    /// with none shows that none of its calls allocated.
    /// </summary>
    private static long Allocated(Action call)
    {
        long smallest = long.MaxValue;

        for (int round = 0; round < 25; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 200; i++)
            {
                call();
            }

            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return smallest;
    }

    [Fact]
    public void LookingUpTheMethodForAKnownShapeAllocatesNothing()
    {
        DataTable table = Table((1, "a"));
        DataRow row = table.Rows[0];
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "select 1 as Id, 'a' as Name";
        using SqliteDataReader reader = command.ExecuteReader();
        Assert.True(reader.Read());

        // Once to compile, then a few times for the run time to settle.
        for (int i = 0; i < 100; i++)
        {
            Mapper<PartDto>.For(row);
            Mapper<PartDto>.For(reader);
        }

        long rows = Allocated(() => Mapper<PartDto>.For(row));
        long readers = Allocated(() => Mapper<PartDto>.For(reader));

        Assert.Equal((0L, 0L), (rows, readers));
    }
}
