using IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>Bulk insert on SQLite in memory: objects, readers and CSV into a table.</summary>
public sealed class BulkInsertTests : IDisposable
{
    private sealed class Purchase
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public long Quantity { get; set; }
        public double Weight { get; set; }
        public int? Shelf { get; set; }
    }

    private sealed class Stored
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public long Quantity { get; set; }
        public double Weight { get; set; }
        public int? Shelf { get; set; }
        public string? Status { get; set; }
    }

    private sealed class WithExtra
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Colour { get; set; }
    }

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public BulkInsertTests()
    {
        _connection.Open();
        Execute("""
            create table Purchase (
                Id integer primary key, Name text not null, Quantity integer not null,
                Weight real not null, Shelf integer, Status text not null default 'new')
            """);
        Execute("create table Source (Id integer, Name text, Quantity integer, Weight real, Shelf integer)");
        Execute("insert into Source values (1, 'Anvil', 4, 22.5, 7), (2, 'Saw', 10, 0.75, null)");
    }

    public void Dispose() => _connection.Dispose();

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private List<Stored> Stored_()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select * from Purchase order by Id";
        using SqliteDataReader reader = command.ExecuteReader();
        return Mapper<Stored>.MapAll(reader);
    }

    private static List<Purchase> Objects() =>
    [
        new() { Id = 1, Name = "Anvil", Quantity = 4, Weight = 22.5, Shelf = 7 },
        new() { Id = 2, Name = "Saw", Quantity = 10, Weight = 0.75, Shelf = null },
        new() { Id = 3, Name = "Drill", Quantity = 1, Weight = 1.5, Shelf = 2 },
    ];

    private static void AssertObjects(List<Stored> rows)
    {
        Assert.Equal(3, rows.Count);
        Assert.Equal("Anvil", rows[0].Name);
        Assert.Equal(4, rows[0].Quantity);
        Assert.Equal(22.5, rows[0].Weight);
        Assert.Equal(7, rows[0].Shelf);
        Assert.Null(rows[1].Shelf);
        Assert.Equal("Drill", rows[2].Name);
        Assert.All(rows, row => Assert.Equal("new", row.Status));
    }

    [Fact]
    public void ObjectsAreInsertedAndTheCountIsReturned()
    {
        long count = _connection.BulkInsert("Purchase", Objects());

        Assert.Equal(3, count);
        AssertObjects(Stored_());
    }

    [Fact]
    public void AReaderIsInserted()
    {
        Execute("insert into Source values (3, 'Drill', 1, 1.5, 2)");
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select * from Source order by Id";
        using SqliteDataReader reader = command.ExecuteReader();

        Assert.Equal(3, _connection.BulkInsert("Purchase", reader));
        reader.Close();
        AssertObjects(Stored_());
    }

    [Fact]
    public void CsvIsStreamedIntoATable()
    {
        MemoryStream stream = new(Encoding.UTF8.GetBytes(
            "Id,Name,Quantity,Weight,Shelf\n1,Anvil,4,22.5,7\n2,Saw,10,0.75,\n3,Drill,1,1.5,2\n"));
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal(3, _connection.BulkInsert("Purchase", csv));
        AssertObjects(Stored_());
    }

    [Fact]
    public void ColumnsAreMatchedIgnoringCaseAndUnderscores()
    {
        MemoryStream stream = new(Encoding.UTF8.GetBytes("ID,NAME,quantity,wei_ght\n1,Anvil,4,22.5\n"));
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal(1, _connection.BulkInsert("Purchase", csv));
        Assert.Equal(22.5, Stored_()[0].Weight);
    }

    [Fact]
    public void ASourceColumnWithoutADestinationIsAnErrorNamingIt()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => _connection.BulkInsert("Purchase", new List<WithExtra> { new() { Id = 1, Name = "a", Colour = "red" } }));

        Assert.Contains("Colour", error.Message);
        Assert.Empty(Stored_());
    }

    [Fact]
    public void ADestinationColumnWithoutASourceKeepsItsDefault()
    {
        _connection.BulkInsert("Purchase", Objects());

        Assert.All(Stored_(), row => Assert.Equal("new", row.Status));
    }

    [Fact]
    public void ARowThatViolatesAConstraintUndoesEverything()
    {
        List<Purchase> rows = Objects();
        rows[2].Name = null;

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", rows));

        Assert.Empty(Stored_());
    }

    [Fact]
    public void ADuplicateKeyHalfwayUndoesEverything()
    {
        List<Purchase> rows = Objects();
        rows[2].Id = 1;

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", rows));

        Assert.Empty(Stored_());
    }

    [Fact]
    public void AGivenTransactionDecidesWhetherTheRowsStay()
    {
        using (DbTransaction rolledBack = _connection.BeginTransaction())
        {
            Assert.Equal(3, _connection.BulkInsert("Purchase", Objects(), rolledBack));
            rolledBack.Rollback();
        }

        Assert.Empty(Stored_());

        using (DbTransaction committed = _connection.BeginTransaction())
        {
            _connection.BulkInsert("Purchase", Objects(), committed);
            committed.Commit();
        }

        Assert.Equal(3, Stored_().Count);
    }

    [Fact]
    public void AFailureInAGivenTransactionLeavesItsEarlierWork()
    {
        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.BulkInsert("Purchase", Objects(), transaction);
        List<Purchase> again = Objects();

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", again, transaction));
        transaction.Commit();

        Assert.Equal(3, Stored_().Count);
    }

    [Fact]
    public async Task TheAsyncFormsInsertObjectsReadersAndCsv()
    {
        Assert.Equal(3, await _connection.BulkInsertAsync("Purchase", Objects()));
        AssertObjects(Stored_());
        Execute("delete from Purchase");

#if !NETFRAMEWORK
        await
#endif
        using (SqliteCommand command = _connection.CreateCommand())
        {
            command.CommandText = "select * from Source";
#if !NETFRAMEWORK
            await
#endif
            using SqliteDataReader reader = await command.ExecuteReaderAsync();
            Assert.Equal(2, await _connection.BulkInsertAsync("Purchase", reader));
        }

        Assert.Equal(2, Stored_().Count);
        Execute("delete from Purchase");

        MemoryStream stream = new(Encoding.UTF8.GetBytes("Id,Name,Quantity,Weight\n1,A,1,1\n2,B,2,2\n"));
        await using CsvReader csv = Csv.From(stream).Open();
        Assert.Equal(2, await _connection.BulkInsertAsync("Purchase", csv));
        Assert.Equal(["A", "B"], Stored_().Select(row => row.Name));
    }

    [Fact]
    public async Task AnAsyncFailureUndoesEverything()
    {
        List<Purchase> rows = Objects();
        rows[2].Id = 1;

        await Assert.ThrowsAnyAsync<Exception>(() => _connection.BulkInsertAsync("Purchase", rows));

        Assert.Empty(Stored_());
    }

    [Fact]
    public void ManyCsvRowsAreStreamedIntoATable()
    {
        const int Count = 50_000;
        MemoryStream stream = new();
        using (StreamWriter writer = new(stream, new UTF8Encoding(false), 4096, leaveOpen: true))
        {
            writer.WriteLine("Id,Name,Quantity,Weight");
            for (int i = 1; i <= Count; i++)
            {
                writer.WriteLine($"{i},\"n, {i}\",{i * 2},{i}.5");
            }
        }

        stream.Position = 0;
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal(Count, _connection.BulkInsert("Purchase", csv));
        List<Stored> rows = Stored_();
        Assert.Equal(Count, rows.Count);
        Assert.Equal("n, 777", rows[776].Name);
        Assert.Equal(1554, rows[776].Quantity);
        Assert.Equal(777.5, rows[776].Weight);
    }

    [Fact]
    public void ABlankTableNameAndNullRowsAreRefused()
    {
        Assert.Throws<ArgumentException>(() => _connection.BulkInsert(" ", Objects()));
        Assert.Throws<ArgumentNullException>(() => _connection.BulkInsert<Purchase>("Purchase", null!));
    }

    // ===== Column kinds, names, identity, transactions, shapes of rows, cancellation =====

    public enum Grade
    {
        Low = 1,
        High = 2,
    }

    private sealed record BulkCode(string Value);

    private readonly record struct BulkTag(int Number);

    private sealed record CountedCode(string Value);

    private static int s_conversions;

    static BulkInsertTests()
    {
        // Types of this file only, so that no other test is affected.
        ParameterConversions.Add<BulkCode, string>(code => "code:" + code.Value);
        ParameterConversions.Add<BulkTag, long>(tag => tag.Number * 10L);
        ParameterConversions.Add<CountedCode, string>(code =>
        {
            Interlocked.Increment(ref s_conversions);
            return "counted:" + code.Value;
        });
    }

    private List<object?[]> Raw(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader();
        List<object?[]> rows = [];

        while (reader.Read())
        {
            object?[] row = new object?[reader.FieldCount];
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static void AssertRows(List<object?[]> actual, params object?[][] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[i]);
        }
    }

    private long Count(string table = "Purchase") => Convert.ToInt64(Raw($"select count(*) from {table}")[0][0], CultureInfo.InvariantCulture);

    private static MemoryStream Utf8(string text) => new(new UTF8Encoding(false).GetBytes(text));

    private sealed class Kinds
    {
        public long I { get; set; }
        public double R { get; set; }
        public string? T { get; set; }
        public byte[]? B { get; set; }
        public decimal N { get; set; }
        public bool Bo { get; set; }
        public DateTime Dt { get; set; }
        public DateTime D { get; set; }
    }

    private const string KindsTable = "create table Kinds (I integer, R real, T text, B blob, N numeric, Bo boolean, Dt datetime, D date)";

    [Fact]
    public void ObjectsOfEveryColumnKindSqliteDeclaresAreWrittenAndReadBack()
    {
        Execute(KindsTable);
        DateTime moment = new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234567);
        Kinds row = new() { I = 5, R = 2.5, T = "héllo \U0001F600", B = [0, 1, 2, 255], N = 12.34m, Bo = true, Dt = moment, D = new DateTime(2026, 1, 2) };

        Assert.Equal(1, _connection.BulkInsert("Kinds", new[] { row }));

        Kinds back = Assert.Single(_connection.Query<Kinds>("select * from Kinds"));
        Assert.Equal(5, back.I);
        Assert.Equal(2.5, back.R);
        Assert.Equal(row.T, back.T);
        Assert.Equal(row.B, back.B);
        Assert.Equal(12.34m, back.N);
        Assert.True(back.Bo);
        Assert.Equal(moment, back.Dt);
        Assert.Equal(new DateTime(2026, 1, 2), back.D);

        object?[] raw = Raw("select typeof(I), typeof(R), typeof(T), typeof(B), Dt, D from Kinds")[0];
#if NET8_0_OR_GREATER
        Assert.Equal(["integer", "real", "text", "blob"], raw[..4]);
#else
        Assert.Equal(["integer", "real", "text", "blob"], raw.Take(4).ToArray());
#endif

        // A column declared datetime gets a date and time, a column declared date gets the day only.
        Assert.Equal("2026-01-02 03:04:05.1234567", raw[4]);
        Assert.Equal("2026-01-02", raw[5]);
    }

    [Fact]
    public void CsvTextOfEveryColumnKindIsWrittenAndReadBack()
    {
        Execute(KindsTable);
        using CsvReader csv = Csv.From(Utf8(
            "I,R,T,N,Bo,Dt,D\n5,2.5,hello,12.34,true,2026-01-02T03:04:05.1234567,2026-01-02\n,,,,,,\n7,0.5,\"a,b\",-1,false,2026-12-31 23:59:59,2026-12-31\n")).Open();

        Assert.Equal(3, _connection.BulkInsert("Kinds", csv));

        List<Kinds> back = _connection.Query<Kinds>("select * from Kinds where I is not null order by I");
        Assert.Equal(2, back.Count);
        Assert.Equal(5, back[0].I);
        Assert.Equal(2.5, back[0].R);
        Assert.Equal("hello", back[0].T);
        Assert.Equal(12.34m, back[0].N);
        Assert.True(back[0].Bo);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234567), back[0].Dt);
        Assert.Equal(new DateTime(2026, 1, 2), back[0].D);
        Assert.Equal("a,b", back[1].T);
        Assert.False(back[1].Bo);
        Assert.Equal(new DateTime(2026, 12, 31, 23, 59, 59), back[1].Dt);

        object?[] nulls = Raw("select I, R, T, B, N, Bo, Dt, D from Kinds where I is null")[0];
        Assert.All(nulls, value => Assert.Null(value));
    }

    [Fact]
    public void ABooleanIsReadBackWhateverTheDeclaredTypeOfItsColumn()
    {
        Execute("create table Flags (A integer, B boolean, C text, D numeric)");

        _connection.BulkInsert("Flags", new[] { new { A = true, B = true, C = true, D = false } });

        Assert.True(_connection.ExecuteScalar<bool>("select A from Flags"));
        Assert.True(_connection.ExecuteScalar<bool>("select B from Flags"));
        Assert.True(_connection.ExecuteScalar<bool>("select C from Flags"));
        Assert.False(_connection.ExecuteScalar<bool>("select D from Flags"));
    }

    private sealed class WithEnums
    {
        public Grade L1 { get; set; }
        public Grade L2 { get; set; }
        public Grade? L3 { get; set; }
        public Grade? L4 { get; set; }
    }

    [Fact]
    public void EnumsGoToAnIntegerColumnAsNumbersAndToATextColumnAsNames()
    {
        Execute("create table Levels (L1 integer, L2 text, L3 integer, L4 text)");

        _connection.BulkInsert("Levels", new List<WithEnums> { new() { L1 = Grade.High, L2 = Grade.High, L3 = null, L4 = Grade.Low } });

        AssertRows(Raw("select L1, L2, L3, L4 from Levels"), [2L, "High", null, "Low"]);
    }

    private sealed class WithGuids
    {
        public Guid G { get; set; }
        public Guid? H { get; set; }
    }

    private sealed class WithGuid
    {
        public Guid G { get; set; }
    }

    [Fact]
    public void GuidsAreWrittenToTextAndBlobColumnsAndReadBack()
    {
        Guid guid = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");
        Execute("create table Guids (G text, H text)");

        _connection.BulkInsert("Guids", new List<WithGuids> { new() { G = guid, H = guid }, new() { G = Guid.Empty, H = null } });

        List<WithGuids> back = _connection.Query<WithGuids>("select * from Guids order by rowid");
        Assert.Equal(guid, back[0].G);
        Assert.Equal(guid, back[0].H);
        Assert.Equal(Guid.Empty, back[1].G);
        Assert.Null(back[1].H);
        Assert.Equal("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11", Raw("select G from Guids order by rowid")[0][0]);
    }

    [Fact]
    public void AGuidIntoABlobColumnIsWrittenAsItsBytes()
    {
        Execute("create table GuidBlobs (G blob)");
        Guid guid = Guid.NewGuid();

        _connection.BulkInsert("GuidBlobs", new List<WithGuid> { new() { G = guid } });

        AssertRows(Raw("select typeof(G), G from GuidBlobs"), ["blob", guid.ToByteArray()]);
    }

    private sealed class WithNullables
    {
        public int? A { get; set; }
        public string? B { get; set; }
        public DateTime? C { get; set; }
        public Guid? D { get; set; }
        public byte[]? E { get; set; }
        public double? F { get; set; }
        public Grade? G { get; set; }
    }

    [Fact]
    public void NullableMembersAndNullsAreWritten()
    {
        Execute("create table Nulls (A integer, B text, C datetime, D text, E blob, F real, G integer)");
        Guid guid = Guid.NewGuid();

        _connection.BulkInsert("Nulls", new List<WithNullables>
        {
            new(),
            new() { A = 1, B = "x", C = new DateTime(2026, 1, 2), D = guid, E = [], F = 0.5, G = Grade.High },
        });

        object?[] empty = Raw("select * from Nulls order by rowid")[0];
        Assert.All(empty, value => Assert.Null(value));
        object?[] full = Raw("select A, B, C, D, E, F, G, typeof(E) from Nulls order by rowid")[1];
        Assert.Equal([1L, "x", "2026-01-02 00:00:00", guid.ToString(), Array.Empty<byte>(), 0.5, 2L, "blob"], full);
    }

    private sealed class WithBlob
    {
        public int Id { get; set; }
        public byte[]? Data { get; set; }
    }

    [Fact]
    public void BytesAreWrittenIncludingEmptyAndLargeOnes()
    {
        Execute("create table Blobs (Id integer, Data blob)");
        byte[] large = new byte[3_000_000];
        new Random(5).NextBytes(large);

        _connection.BulkInsert("Blobs", new List<WithBlob> { new() { Id = 1, Data = [] }, new() { Id = 2, Data = large }, new() { Id = 3, Data = null } });

        List<WithBlob> back = _connection.Query<WithBlob>("select * from Blobs order by Id");
        Assert.Empty(back[0].Data!);
        Assert.True(large.AsSpan().SequenceEqual(back[1].Data));
        Assert.Null(back[2].Data);
    }

    private sealed class WithConversions
    {
        public BulkCode? Code { get; set; }
        public BulkTag Tag { get; set; }
        public BulkTag? MaybeTag { get; set; }
        public string? Note { get; set; }
    }

    [Fact]
    public void MembersOfATypeWithARegisteredConversionAreWrittenAsTheConversionMakesThem()
    {
        Execute("create table Converted (Code text, Tag integer, MaybeTag integer, Note text)");

        _connection.BulkInsert("Converted", new List<WithConversions>
        {
            new() { Code = new BulkCode("abc"), Tag = new BulkTag(4), MaybeTag = new BulkTag(5), Note = "n" },
            new() { Code = null, Tag = new BulkTag(0), MaybeTag = null, Note = null },
        });

        AssertRows(Raw("select Code, Tag, MaybeTag, Note from Converted order by rowid"), ["code:abc", 40L, 50L, "n"], [null, 0L, null, null]);
    }

    private sealed class WithOddNames
    {
        [SourceName("first name")]
        public string? First { get; set; }

        [System.ComponentModel.DataAnnotations.Schema.Column("say \"hi\"")]
        public int Say { get; set; }
    }

    [Fact]
    public void NamesWithSpacesAndQuotesAreWritten()
    {
        Execute("create table \"Odd \"\"Table\"\"\" (\"first name\" text, \"say \"\"hi\"\"\" integer, Plain text)");

        Assert.Equal(1, _connection.BulkInsert("\"Odd \"\"Table\"\"\"", new List<WithOddNames> { new() { First = "Ann", Say = 3 } }));
        using CsvReader csv = Csv.From(Utf8("first name,\"say \"\"hi\"\"\"\nBob,4\n")).Open();
        Assert.Equal(1, _connection.BulkInsert("\"Odd \"\"Table\"\"\"", csv));

        AssertRows(Raw("select \"first name\", \"say \"\"hi\"\"\" from \"Odd \"\"Table\"\"\" order by rowid"), ["Ann", 3L], ["Bob", 4L]);
    }

    [Fact]
    public void AHostileCsvHeaderIsRefusedAsAnUnknownColumnAndNothingIsDropped()
    {
        Execute("create table Target (Id integer, V text)");
        Execute("insert into Target values (1, 'kept')");
        using CsvReader csv = Csv.From(Utf8("Id,\"x\"\"); drop table Target; --\"\n2,3\n")).Open();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Target", csv));

        Assert.Contains("drop table Target", error.Message);
        Assert.Equal(1, Count("Target"));
        Assert.Equal("kept", Raw("select V from Target")[0][0]);

        using CsvReader second = Csv.From(Utf8("Id,V\"); drop table Target; --\n2,3\n")).Open();
        Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Target", second));
        Assert.Equal(1, Count("Target"));
    }

    private sealed class WithId
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    [Fact]
    public void AnAutoincrementColumnIsLeftToTheDatabaseUnlessKeepIdentityIsTrue()
    {
        Execute("create table Auto (Id integer primary key autoincrement, Name text)");
        List<WithId> rows = [new() { Id = 100, Name = "a" }, new() { Id = 200, Name = "b" }];

        Assert.Equal(2, _connection.BulkInsert("Auto", rows));
        AssertRows(Raw("select Id, Name from Auto order by Id"), [1L, "a"], [2L, "b"]);

        Execute("delete from Auto");
        Assert.Equal(2, _connection.BulkInsert("Auto", rows, keepIdentity: true));
        AssertRows(Raw("select Id, Name from Auto order by Id"), [100L, "a"], [200L, "b"]);
    }

    [Fact]
    public void AutoincrementCsvColumnsAreSkippedAndAnIdentityOnlySourceHasNothingToInsert()
    {
        Execute("create table Auto (Id integer primary key autoincrement, Name text)");
        using CsvReader csv = Csv.From(Utf8("Id,Name\n100,a\n200,b\n")).Open();
        Assert.Equal(2, _connection.BulkInsert("Auto", csv));
        AssertRows(Raw("select Id from Auto order by Id"), [1L], [2L]);

        using CsvReader only = Csv.From(Utf8("Id\n100\n")).Open();
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Auto", only));
        Assert.Contains("Nothing to insert", error.Message);
        Assert.Equal(2, Count("Auto"));
    }

    [Fact]
    public void AnEmptySourceWritesNothingAndReturnsZero()
    {
        _connection.BulkInsert("Purchase", Objects().Take(1));
        Assert.Equal(0, _connection.BulkInsert("Purchase", new List<Purchase>()));
        Assert.Equal(0, _connection.BulkInsert("Purchase", Enumerable.Empty<Purchase>()));
        using (CsvReader headerOnly = Csv.From(Utf8("Id,Name,Quantity,Weight\n")).Open())
        {
            Assert.Equal(0, _connection.BulkInsert("Purchase", headerOnly));
        }

        using (SqliteCommand command = _connection.CreateCommand())
        {
            command.CommandText = "select * from Source where 1 = 0";
            using SqliteDataReader none = command.ExecuteReader();
            Assert.Equal(0, _connection.BulkInsert("Purchase", none));
        }

        Assert.Equal(1, Count());
    }

    [Fact]
    public void AFileWithNoColumnsAtAllHasNothingToInsert()
    {
        using CsvReader noFile = Csv.From(Utf8("")).Open();

        Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Purchase", noFile));
        Assert.Equal(0, Count());
    }

    [Fact]
    public async Task AnEmptySourceWritesNothingAsynchronously()
    {
        Assert.Equal(0, await _connection.BulkInsertAsync("Purchase", new List<Purchase>()));
        await using CsvReader headerOnly = Csv.From(Utf8("Id,Name,Quantity,Weight\n")).Open();
        Assert.Equal(0, await _connection.BulkInsertAsync("Purchase", headerOnly));
        Assert.Equal(0, Count());
    }

    [Fact]
    public void FiftyThousandObjectsAreWritten()
    {
        const int Rows = 50_000;
        IEnumerable<Purchase> Many()
        {
            for (int i = 1; i <= Rows; i++)
            {
                yield return new Purchase { Id = i, Name = "n" + i, Quantity = i * 2L, Weight = i / 4.0, Shelf = i % 5 == 0 ? null : i % 5 };
            }
        }

        Assert.Equal(Rows, _connection.BulkInsert("Purchase", Many()));

        object?[] sums = Raw("select count(*), sum(Quantity), sum(Weight), count(Shelf) from Purchase")[0];
        Assert.Equal(Rows, Convert.ToInt32(sums[0], CultureInfo.InvariantCulture));
        Assert.Equal(Rows * (Rows + 1L), Convert.ToInt64(sums[1], CultureInfo.InvariantCulture));
        Assert.Equal(Rows * (Rows + 1L) / 8.0, Convert.ToDouble(sums[2], CultureInfo.InvariantCulture));
        Assert.Equal(Rows - (Rows / 5), Convert.ToInt32(sums[3], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AViolationInRowThreeOfFiveWritesNothing()
    {
        List<Purchase> rows = [.. Objects(), new() { Id = 4, Name = "d", Quantity = 1, Weight = 1 }, new() { Id = 5, Name = "e", Quantity = 1, Weight = 1 }];
        rows[2].Name = null;

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", rows));

        Assert.Equal(0, Count());
    }

    [Fact]
    public void AViolationInAGivenTransactionLeavesTheTransactionUsableAndItsEarlierWorkIntact()
    {
        List<Purchase> rows = [.. Objects(), new() { Id = 4, Name = "d", Quantity = 1, Weight = 1 }, new() { Id = 5, Name = "e", Quantity = 1, Weight = 1 }];
        rows[2].Name = null;

        using DbTransaction transaction = _connection.BeginTransaction();
        using (SqliteCommand early = _connection.CreateCommand())
        {
            early.Transaction = (SqliteTransaction)transaction;
            early.CommandText = "insert into Purchase (Id, Name, Quantity, Weight) values (100, 'early', 1, 1)";
            early.ExecuteNonQuery();
        }

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", rows, transaction));

        // Rows one and two of the failed call must not stay behind in the transaction.
        AssertRows(Raw("select Id from Purchase order by Id"), [100L]);

        using (SqliteCommand later = _connection.CreateCommand())
        {
            later.Transaction = (SqliteTransaction)transaction;
            later.CommandText = "insert into Purchase (Id, Name, Quantity, Weight) values (101, 'later', 1, 1)";
            later.ExecuteNonQuery();
        }

        transaction.Commit();
        AssertRows(Raw("select Id from Purchase order by Id"), [100L], [101L]);
    }

    [Fact]
    public async Task AnAsynchronousViolationInAGivenTransactionLeavesNothingOfTheFailedCall()
    {
        List<Purchase> rows = [.. Objects(), new() { Id = 4, Name = "d", Quantity = 1, Weight = 1 }];
        rows[2].Name = null;

#if !NETFRAMEWORK
        await
#endif
        using DbTransaction transaction = await _connection.BeginTransactionAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => _connection.BulkInsertAsync("Purchase", rows, transaction));

        Assert.Equal(0, Count());
        await transaction.CommitAsync();
        Assert.Equal(0, Count());
    }

    [Fact]
    public void AValueThatDoesNotParseHalfWayThroughACsvFileWritesNothing()
    {
        using CsvReader csv = Csv.From(Utf8("Id,Name,Quantity,Weight\n1,a,1,1\n2,b,2,2\n3,c,abc,3\n4,d,4,4\n")).Open();

        // The engine may wrap the reader's FormatException; the line, the column and the text stay in the message.
        Exception error = Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", csv));

        Assert.Contains("Line 4, column 'Quantity': 'abc'", error.ToString());
        Assert.Equal(0, Count());
    }

    private static string TemporaryDatabase(out string connectionString)
    {
        string path = Path.Combine(Path.GetTempPath(), "isomerace-" + Guid.NewGuid().ToString("N") + ".db");
        connectionString = $"Data Source={path};Pooling=False";
        using SqliteConnection setup = new(connectionString);
        setup.Open();
        using SqliteCommand command = setup.CreateCommand();
        command.CommandText = "create table Purchase (Id integer primary key, Name text not null, Quantity integer not null, Weight real not null, Shelf integer, Status text not null default 'new')";
        command.ExecuteNonQuery();
        return path;
    }

    private static long CountIn(string connectionString)
    {
        using SqliteConnection other = new(connectionString);
        other.Open();
        using SqliteCommand command = other.CreateCommand();
        command.CommandText = "select count(*) from Purchase";
        return (long)command.ExecuteScalar()!;
    }

    [Fact]
    public void AClosedConnectionIsOpenedForTheCallAndClosedAgainEvenWhenTheInsertThrows()
    {
        string path = TemporaryDatabase(out string connectionString);
        try
        {
            using SqliteConnection closed = new(connectionString);
            Assert.Equal(ConnectionState.Closed, closed.State);

            Assert.Equal(3, closed.BulkInsert("Purchase", Objects()));
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.Equal(3, CountIn(connectionString));

            List<Purchase> bad = Objects();
            bad[2].Id = 10;
            bad[2].Name = null;
            Assert.ThrowsAny<Exception>(() => closed.BulkInsert("Purchase", bad));
            Assert.Equal(ConnectionState.Closed, closed.State);

            Assert.Throws<InvalidOperationException>(
                () => closed.BulkInsert("Purchase", new List<WithExtra> { new() { Id = 20, Name = "a", Colour = "red" } }));
            Assert.Equal(ConnectionState.Closed, closed.State);

            Assert.ThrowsAny<Exception>(() => closed.BulkInsert("NoSuchTable", Objects()));
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.Equal(3, CountIn(connectionString));

            // An open connection is left open.
            closed.Open();
            Assert.Equal(1, closed.BulkInsert("Purchase", new List<Purchase> { new() { Id = 30, Name = "x", Quantity = 1, Weight = 1 } }));
            Assert.Equal(ConnectionState.Open, closed.State);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AClosedConnectionIsOpenedAndClosedAgainByTheAsynchronousFormToo()
    {
        string path = TemporaryDatabase(out string connectionString);
        try
        {
#if !NETFRAMEWORK
            await
#endif
            using SqliteConnection closed = new(connectionString);

            Assert.Equal(3, await closed.BulkInsertAsync("Purchase", Objects()));
            Assert.Equal(ConnectionState.Closed, closed.State);

            List<Purchase> bad = Objects();
            bad[2].Id = 10;
            bad[2].Name = null;
            await Assert.ThrowsAnyAsync<Exception>(() => closed.BulkInsertAsync("Purchase", bad));
            Assert.Equal(ConnectionState.Closed, closed.State);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => closed.BulkInsertAsync("Purchase", new List<WithExtra> { new() { Id = 20, Name = "a", Colour = "red" } }));
            Assert.Equal(ConnectionState.Closed, closed.State);

            using CancellationTokenSource cancelled = new();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => closed.BulkInsertAsync("Purchase", Objects(), cancellationToken: cancelled.Token));
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.Equal(3, CountIn(connectionString));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task TheReaderOverloadsLeaveTheReaderOpen()
    {
        using CsvReader csv = Csv.From(Utf8("Id,Name,Quantity,Weight\n1,a,1,1\n")).Open();
        Assert.Equal(1, _connection.BulkInsert("Purchase", csv));
        Assert.False(csv.IsClosed);
        Assert.False(csv.Read());

        await using CsvReader second = Csv.From(Utf8("Id,Name,Quantity,Weight\n2,b,1,1\n")).Open();
        Assert.Equal(1, await _connection.BulkInsertAsync("Purchase", second));
        Assert.False(second.IsClosed);

        Execute("delete from Purchase");
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select * from Source";
        using SqliteDataReader reader = command.ExecuteReader();
        Assert.Equal(2, _connection.BulkInsert("Purchase", reader));
        Assert.False(reader.IsClosed);
    }

    [Fact]
    public async Task AScalarOrMemberlessTypeOfRowIsNotSupported()
    {
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { 1, 2 }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { "a" }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { Guid.NewGuid() }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { DateTime.Now }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { 1m }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new int?[] { 1 }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { Grade.Low }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new[] { new byte[] { 1 } }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new List<Memberless> { new() }));
        Assert.Throws<NotSupportedException>(() => _connection.BulkInsert("Purchase", new List<OnlyObjects> { new() }));
        await Assert.ThrowsAsync<NotSupportedException>(() => _connection.BulkInsertAsync("Purchase", new[] { 1, 2 }));
        await Assert.ThrowsAsync<NotSupportedException>(() => _connection.BulkInsertAsync("Purchase", new List<Memberless>()));
        Assert.Equal(0, Count());
    }

    private sealed class Memberless
    {
        private int _hidden;

        internal int Internal { get; set; }

        public int Hidden() => _hidden;
    }

    private sealed class OnlyObjects
    {
        public List<int> Numbers { get; set; } = [];
        public Purchase? Inner { get; set; }
    }

    private struct PurchaseStruct
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public long Quantity;
        public double Weight;
        public int? Shelf;
    }

    private sealed record PurchaseRecord(int Id, string Name, long Quantity, double Weight, int? Shelf);

    private readonly record struct PurchaseRecordStruct(int Id, string Name, long Quantity, double Weight, int? Shelf);

    private sealed class PurchaseFields
    {
        public int Id;
        public string? Name;
        public long Quantity;
        public double Weight;
        public int? Shelf;

        // Never used: it is here to be passed over.
#pragma warning disable CS0169
        private int _private;
#pragma warning restore CS0169
        internal int Internal;
    }

    private class PurchaseBase
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public long Quantity { get; set; }
        public double Weight { get; set; }
    }

    private sealed class PurchaseDerived : PurchaseBase
    {
        public string? Extra { get; set; }
    }

    [Fact]
    public void StructsRecordsAndFieldsAreRowsToo()
    {
        Assert.Equal(1, _connection.BulkInsert("Purchase", new[] { new PurchaseStruct { Id = 1, Name = "s", Quantity = 2, Weight = 3.5, Shelf = 4 } }));
        Assert.Equal(1, _connection.BulkInsert("Purchase", new[] { new PurchaseRecord(2, "r", 3, 4.5, null) }));
        Assert.Equal(1, _connection.BulkInsert("Purchase", new[] { new PurchaseRecordStruct(3, "rs", 4, 5.5, 6) }));
        Assert.Equal(1, _connection.BulkInsert("Purchase", new[] { new PurchaseFields { Id = 4, Name = "f", Quantity = 5, Weight = 6.5, Shelf = 7 } }));

        AssertRows(Raw("select Id, Name, Quantity, Weight, Shelf from Purchase order by Id"),
            [1L, "s", 2L, 3.5, 4L], [2L, "r", 3L, 4.5, null], [3L, "rs", 4L, 5.5, 6L], [4L, "f", 5L, 6.5, 7L]);
    }

    [Fact]
    public void RowsOfADerivedClassInAListOfTheBaseWriteTheBaseColumns()
    {
        List<PurchaseBase> rows =
        [
            new PurchaseDerived { Id = 1, Name = "d", Quantity = 1, Weight = 1, Extra = "ignored" },
            new PurchaseBase { Id = 2, Name = "b", Quantity = 2, Weight = 2 },
        ];

        Assert.Equal(2, _connection.BulkInsert("Purchase", rows));

        AssertRows(Raw("select Name from Purchase order by Id"), ["d"], ["b"]);

        List<PurchaseDerived> derived = [new() { Id = 3, Name = "x", Quantity = 1, Weight = 1, Extra = "no column" }];
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Purchase", derived));
        Assert.Contains("Extra", error.Message);
    }

    [Fact]
    public void ANullObjectInTheRowsIsRefusedAndNothingIsWritten()
    {
        List<Purchase?> rows = [.. Objects(), null];

        Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Purchase", rows!));

        Assert.Equal(0, Count());
    }

    private sealed class WithDate
    {
        [SourceName("quantity_")]
        public DateTime When { get; set; }
    }

    [Fact]
    public void ASourceColumnThatCannotBeConvertedNamesBothColumnsAndTypes()
    {
        // The engine has no conversion from a DateTime to a number: an InvalidOperationException, as the plan is made.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => _connection.BulkInsert("Purchase", new List<WithDate> { new() { When = DateTime.Now } }));

        Assert.Contains("quantity_", error.Message);
        Assert.Contains("DateTime", error.Message);
        Assert.Contains("'Quantity'", error.Message);
        Assert.Contains("Int64", error.Message);
    }

    [Fact]
    public void TwoSourceColumnsForOneDestinationColumnAreAnError()
    {
        using CsvReader csv = Csv.From(Utf8("Id,ID,Name,Quantity,Weight\n1,1,a,1,1\n")).Open();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Purchase", csv));

        Assert.Contains("'Id'", error.Message);
        Assert.Contains("'ID'", error.Message);
        Assert.Equal(0, Count());

        using CsvReader underscores = Csv.From(Utf8("quantity,quant_ity,Id,Name,Weight\n1,1,1,a,1\n")).Open();
        Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("Purchase", underscores));
    }

    [Fact]
    public void ColumnsMatchIgnoringUnderscoresAndCaseAndAnUnfedColumnKeepsItsDefault()
    {
        Execute("create table Orders (OrderId integer, CustomerName text, Note text default 'none')");
        using CsvReader csv = Csv.From(Utf8("order_id,CUSTOMER_NAME\n1,Ann\n")).Open();

        Assert.Equal(1, _connection.BulkInsert("Orders", csv));

        AssertRows(Raw("select OrderId, CustomerName, Note from Orders"), [1L, "Ann", "none"]);
    }

    [Theory]
    [InlineData("Purchase")]
    [InlineData("main.Purchase")]
    [InlineData("\"Purchase\"")]
    [InlineData("[Purchase]")]
    [InlineData("main.\"Purchase\"")]
    public void TheTableNameIsPutIntoSqlAsWritten(string table)
    {
        Assert.Equal(3, _connection.BulkInsert(table, Objects()));
        Assert.Equal(3, Count());
    }

    [Fact]
    public async Task ACommandTimeoutIsAccepted()
    {
        Assert.Equal(3, _connection.BulkInsert("Purchase", Objects(), commandTimeout: 7));
        Execute("delete from Purchase");
        Assert.Equal(3, await _connection.BulkInsertAsync("Purchase", Objects(), commandTimeout: 7));
    }

    [Fact]
    public void LongAndUnusualTextIsWrittenAsItIs()
    {
        string huge = new string('x', 500_000) + "\U0001F600" + new string('é', 100_000);
        List<Purchase> rows =
        [
            new() { Id = 1, Name = huge, Quantity = 1, Weight = 1 },
            new() { Id = 2, Name = "line\nbreak \"quoted\" 'single' ; -- /* x */", Quantity = 1, Weight = 1 },
            new() { Id = 3, Name = "", Quantity = 1, Weight = 1 },
            new() { Id = 4, Name = "  spaces  ", Quantity = 1, Weight = 1 },
        ];

        _connection.BulkInsert("Purchase", rows);

        Assert.Equal(rows.Select(row => row.Name), Raw("select Name from Purchase order by Id").Select(row => row[0]));
    }

    private static IEnumerable<Purchase> Slowly(int count, Action? at, int when)
    {
        for (int i = 1; i <= count; i++)
        {
            if (i == when)
            {
                at?.Invoke();
            }

            yield return new Purchase { Id = i, Name = "n" + i, Quantity = i, Weight = i };
        }
    }

    [Fact]
    public async Task CancellingBeforeTheWriteWritesNothingAndLeavesTheConnectionOpen()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _connection.BulkInsertAsync("Purchase", Objects(), cancellationToken: cancelled.Token));

        Assert.Equal(ConnectionState.Open, _connection.State);
        Assert.Equal(0, Count());
    }

    [Fact]
    public async Task CancellingDuringTheWriteWritesNothing()
    {
        using CancellationTokenSource source = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _connection.BulkInsertAsync("Purchase", Slowly(5000, source.Cancel, 2500), cancellationToken: source.Token));

        Assert.Equal(ConnectionState.Open, _connection.State);
        Assert.Equal(0, Count());
    }

    [Fact]
    public async Task CancellingDuringTheWriteOfACsvFileWritesNothing()
    {
        StringBuilder text = new("Id,Name,Quantity,Weight\n");
        for (int i = 1; i <= 5000; i++)
        {
            text.Append(i).Append(",n,1,1\n");
        }

        using CancellationTokenSource source = new();
        await using CsvReader csv = Csv.From(Utf8(text.ToString())).Open();
        using DbDataReader watching = new CancelAfter(csv, 2500, source);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _connection.BulkInsertAsync("Purchase", watching, cancellationToken: source.Token));

        Assert.Equal(0, Count());
    }

    /// <summary>Passes a reader on, and cancels after the given number of rows.</summary>
    private sealed class CancelAfter(DbDataReader inner, int rows, CancellationTokenSource source) : DbDataReader
    {
        private int _count;

        public override int FieldCount => inner.FieldCount;
        public override int Depth => inner.Depth;
        public override bool HasRows => inner.HasRows;
        public override bool IsClosed => inner.IsClosed;
        public override int RecordsAffected => inner.RecordsAffected;
        public override object this[int ordinal] => inner[ordinal];
        public override object this[string name] => inner[name];
        public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);
        public override byte GetByte(int ordinal) => inner.GetByte(ordinal);
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
        public override char GetChar(int ordinal) => inner.GetChar(ordinal);
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
        public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);
        public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);
        public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);
        public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);
        public override System.Collections.IEnumerator GetEnumerator() => inner.GetEnumerator();
        public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);
        public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);
        public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);
        public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);
        public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);
        public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);
        public override string GetName(int ordinal) => inner.GetName(ordinal);
        public override int GetOrdinal(string name) => inner.GetOrdinal(name);
        public override string GetString(int ordinal) => inner.GetString(ordinal);
        public override object GetValue(int ordinal) => inner.GetValue(ordinal);
        public override int GetValues(object[] values) => inner.GetValues(values);
        public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);
        public override bool NextResult() => inner.NextResult();
        public override T GetFieldValue<T>(int ordinal) => inner.GetFieldValue<T>(ordinal);

        public override bool Read() => Count(inner.Read());

        public override async Task<bool> ReadAsync(CancellationToken cancellationToken) => Count(await inner.ReadAsync(cancellationToken));

        private bool Count(bool read)
        {
            if (read && ++_count == rows)
            {
                source.Cancel();
            }

            return read;
        }
    }

    // ===== Savepoints, refused and failed conversions, declared types, other connection classes, member sets =====

    [Fact]
    public async Task CancellingInAGivenTransactionKeepsItsEarlierWorkAndLeavesItUsable()
    {
#if !NETFRAMEWORK
        await
#endif
        using DbTransaction transaction = await _connection.BeginTransactionAsync();
        await _connection.BulkInsertAsync("Purchase", new List<Purchase> { new() { Id = 100_000, Name = "early", Quantity = 1, Weight = 1 } }, transaction);
        using CancellationTokenSource source = new();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _connection.BulkInsertAsync("Purchase", Slowly(5000, source.Cancel, 2500), transaction, cancellationToken: source.Token));

        AssertRows(Raw("select Id from Purchase order by Id"), [100_000L]);
        await _connection.BulkInsertAsync("Purchase", new List<Purchase> { new() { Id = 100_001, Name = "later", Quantity = 1, Weight = 1 } }, transaction);
        await transaction.CommitAsync();
        AssertRows(Raw("select Id from Purchase order by Id"), [100_000L], [100_001L]);
    }

    [Fact]
    public void ACsvFailureInAGivenTransactionLeavesItsEarlierWorkAndItUsable()
    {
        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.BulkInsert("Purchase", Objects().Take(1), transaction);
        using CsvReader csv = Csv.From(Utf8("Id,Name,Quantity,Weight\n10,a,1,1\n11,b,2,2\n12,c,x,3\n")).Open();

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("Purchase", csv, transaction));

        AssertRows(Raw("select Id from Purchase order by Id"), [1L]);
        _connection.BulkInsert("Purchase", Objects().Skip(1).Take(1), transaction);
        transaction.Commit();
        AssertRows(Raw("select Id from Purchase order by Id"), [1L], [2L]);
    }

    [Fact]
    public void ASourceColumnThatCanNeverBeConvertedIsRefusedWhenThePlanIsMadeAndNothingIsWritten()
    {
        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.BulkInsert("Purchase", Objects().Take(1), transaction);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => _connection.BulkInsert("Purchase", new List<WithDate> { new() { When = DateTime.Now } }, transaction));

        Assert.Contains("'quantity_'", error.Message);
        Assert.Contains("'Quantity'", error.Message);
        Assert.Contains("DateTime", error.Message);
        Assert.Contains("Int64", error.Message);
        Assert.Contains("no conversion", error.Message);
        AssertRows(Raw("select Id from Purchase"), [1L]);
    }

    private static DbDataReader Table(object? quantity)
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Quantity", typeof(object));
        table.Columns.Add("Weight", typeof(double));
        table.Rows.Add(1, "a", 5L, 1.0);
        table.Rows.Add(2, "b", quantity, 2.0);
        return table.CreateDataReader();
    }

    [Fact]
    public void AValueThatFailsToConvertIsADataExceptionNamingBothColumns()
    {
        using DbDataReader reader = Table("abc");

        DataException error = Assert.Throws<DataException>(() => _connection.BulkInsert("Purchase", reader));

        Assert.Contains("'Quantity' (Object)", error.Message);
        Assert.Contains("'Quantity' (INTEGER)", error.Message);
        Assert.Contains("Purchase", error.Message);
        Assert.NotNull(error.InnerException);
        Assert.Equal(0, Count());
    }

    [Fact]
    public void AValueThatFailsToConvertInACsvFileNamesTheLineAndBothColumns()
    {
        using CsvReader csv = Csv.From(Utf8("Id,Name,quantity_,Weight\n1,a,1,1\n2,b,2,2\n3,c,abc,3\n")).Open();

        DataException error = Assert.Throws<DataException>(() => _connection.BulkInsert("Purchase", csv));

        Assert.Contains("'quantity_'", error.Message);
        Assert.Contains("'Quantity'", error.Message);
        Assert.Contains("Line 4", error.Message);
        Assert.Equal(0, Count());
    }

    [Fact]
    public void AProviderErrorIsNotWrappedAsAConversionFailure()
    {
        List<Purchase> rows = Objects();
        rows[2].Id = 1;

        Assert.IsType<SqliteException>(Assert.Throws<SqliteException>(() => _connection.BulkInsert("Purchase", rows)));
    }

    private sealed class Declared
    {
        public bool Bo { get; set; }
        public decimal N { get; set; }
        public decimal Dc { get; set; }
        public DateTime Dt { get; set; }
        public DateTime D { get; set; }
        public int I { get; set; }
        public long Bi { get; set; }
        public Guid U { get; set; }
    }

    private const string DeclaredTable = "create table Declared (Bo boolean, N numeric, Dc decimal(10,2), Dt datetime, D date, I int, Bi bigint, U uuid)";

    private const string DeclaredTypes = "select typeof(Bo), typeof(N), typeof(Dc), typeof(Dt), typeof(D), typeof(I), typeof(Bi), typeof(U) from Declared";

    [Fact]
    public void ObjectsGetValuesOfTheTypeEachColumnIsDeclaredWith()
    {
        Execute(DeclaredTable);
        Guid guid = Guid.NewGuid();

        _connection.BulkInsert("Declared", new List<Declared>
        {
            new() { Bo = true, N = 12.5m, Dc = 3.25m, Dt = new DateTime(2026, 3, 4, 5, 6, 7), D = new DateTime(2026, 3, 4), I = 7, Bi = 9_000_000_000, U = guid },
            new() { Bo = false, N = 3m, Dc = 4m, Dt = new DateTime(2026, 3, 4), D = new DateTime(2026, 3, 5), I = -1, Bi = -2, U = Guid.Empty },
        });

        AssertRows(Raw(DeclaredTypes), ["integer", "real", "real", "text", "text", "integer", "integer", "text"], ["integer", "integer", "integer", "text", "text", "integer", "integer", "text"]);
        AssertRows(Raw("select Bo, N, Dc, Dt, D, I, Bi, U from Declared order by rowid"),
            [1L, 12.5, 3.25, "2026-03-04 05:06:07", "2026-03-04", 7L, 9_000_000_000, guid.ToString().ToUpperInvariant()],
            [0L, 3L, 4L, "2026-03-04 00:00:00", "2026-03-05", -1L, -2L, Guid.Empty.ToString().ToUpperInvariant()]);
        List<Declared> back = _connection.Query<Declared>("select * from Declared order by rowid");
        Assert.True(back[0].Bo);
        Assert.Equal(guid, back[0].U);
        Assert.Equal(new DateTime(2026, 3, 4, 5, 6, 7), back[0].Dt);
        Assert.Equal(new DateTime(2026, 3, 4), back[0].D);
    }

    [Fact]
    public void CsvTextGetsValuesOfTheTypeEachColumnIsDeclaredWith()
    {
        Execute(DeclaredTable);
        Guid guid = Guid.NewGuid();
        using CsvReader csv = Csv.From(Utf8($"Bo,N,Dc,Dt,D,I,Bi,U\ntrue,12.5,3.25,2026-03-04T05:06:07,2026-03-04,7,9000000000,{guid}\nfalse,3,4,2026-03-04 00:00:00,2026-03-05,-1,-2,{Guid.Empty}\n")).Open();

        _connection.BulkInsert("Declared", csv);

        AssertRows(Raw(DeclaredTypes), ["integer", "real", "real", "text", "text", "integer", "integer", "text"], ["integer", "integer", "integer", "text", "text", "integer", "integer", "text"]);
        AssertRows(Raw("select Bo, N, Dc, Dt, D, I, Bi, U from Declared order by rowid"),
            [1L, 12.5, 3.25, "2026-03-04 05:06:07", "2026-03-04", 7L, 9_000_000_000, guid.ToString().ToUpperInvariant()],
            [0L, 3L, 4L, "2026-03-04 00:00:00", "2026-03-05", -1L, -2L, Guid.Empty.ToString().ToUpperInvariant()]);
    }

    /// <summary>A connection class that only holds a real one and passes every call on to it.</summary>
    private sealed class Wrapper(DbConnection inner) : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }

        public override string Database => inner.Database;

        public override string DataSource => inner.DataSource;

        public override string ServerVersion => inner.ServerVersion;

        public override ConnectionState State => inner.State;

        public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);

        public override void Close() => inner.Close();

        public override void Open() => inner.Open();

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => inner.BeginTransaction(isolationLevel);

        protected override DbCommand CreateDbCommand() => inner.CreateCommand();
    }

    private sealed class Derived(string connectionString) : SqliteConnection(connectionString);

    [Fact]
    public async Task AConnectionClassThatWrapsAnotherWritesObjectsAndCsvInEveryForm()
    {
        using Wrapper wrapper = new(_connection);

        Assert.Equal(3, wrapper.BulkInsert("Purchase", Objects()));
        AssertObjects(Stored_());
        Execute("delete from Purchase");

        Assert.Equal(3, await wrapper.BulkInsertAsync("Purchase", Objects()));
        AssertObjects(Stored_());
        Execute("delete from Purchase");

        using (CsvReader csv = Csv.From(Utf8("Id,Name,Quantity,Weight,Shelf\n1,Anvil,4,22.5,7\n2,Saw,10,0.75,\n3,Drill,1,1.5,2\n")).Open())
        {
            Assert.Equal(3, wrapper.BulkInsert("Purchase", csv));
        }

        AssertObjects(Stored_());
        Execute("delete from Purchase");

        await using CsvReader asyncCsv = Csv.From(Utf8("Id,Name,Quantity,Weight,Shelf\n1,Anvil,4,22.5,7\n2,Saw,10,0.75,\n3,Drill,1,1.5,2\n")).Open();
        Assert.Equal(3, await wrapper.BulkInsertAsync("Purchase", asyncCsv));
        AssertObjects(Stored_());
    }

    [Fact]
    public void AConnectionClassThatWrapsAnotherKeepsATransactionAndItsSavepoint()
    {
        using Wrapper wrapper = new(_connection);
        using DbTransaction transaction = wrapper.BeginTransaction();
        wrapper.BulkInsert("Purchase", Objects().Take(1), transaction);
        List<Purchase> rows = Objects();
        rows[2].Name = null;

        Assert.ThrowsAny<Exception>(() => wrapper.BulkInsert("Purchase", rows, transaction));

        AssertRows(Raw("select Id from Purchase"), [1L]);
        transaction.Commit();
        Assert.Equal(1, Count());
    }

    [Fact]
    public void AnIdentityColumnBehindAWrapperIsLeftToTheDatabaseThenKept()
    {
        Execute("create table Auto (Id integer primary key autoincrement, Name text)");
        using Wrapper wrapper = new(_connection);
        List<WithId> rows = [new() { Id = 100, Name = "a" }, new() { Id = 200, Name = "b" }];

        wrapper.BulkInsert("Auto", rows);
        AssertRows(Raw("select Id, Name from Auto order by Id"), [1L, "a"], [2L, "b"]);

        Execute("delete from Auto");
        wrapper.BulkInsert("Auto", rows, keepIdentity: true);
        AssertRows(Raw("select Id, Name from Auto order by Id"), [100L, "a"], [200L, "b"]);
    }

    [Fact]
    public void AClassDerivedFromTheSqliteConnectionIsWrittenTo()
    {
        string path = TemporaryDatabase(out string connectionString);
        try
        {
            using (Derived derived = new(connectionString))
            {
                derived.Open();
                Assert.Equal(3, derived.BulkInsert("Purchase", Objects()));
                using CsvReader csv = Csv.From(Utf8("Id,Name,Quantity,Weight\n4,d,1,1\n")).Open();
                Assert.Equal(1, derived.BulkInsert("Purchase", csv));
            }

            Assert.Equal(4, CountIn(connectionString));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private class Base
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private sealed class HidingProperty : Base
    {
        public new int Id { get; set; }
    }

    private sealed class HidingField : Base
    {
        public new string? Name;
    }

    [Fact]
    public void AMemberHiddenWithNewIsOneColumnWithTheDerivedValue()
    {
        Execute("create table Hidden (Id integer, Name text)");

        _connection.BulkInsert("Hidden", new List<HidingProperty> { new() { Id = 5, Name = "x" } });
        _connection.BulkInsert("Hidden", new List<HidingField> { new() { Id = 6, Name = "base" } });

        // The derived property gets 5: the base one, 0, is hidden. A derived field hides a base property too, and gives the name.
        AssertRows(Raw("select Id, Name from Hidden order by rowid"), [5L, "x"], [6L, "base"]);
    }

    private sealed class Counted
    {
        public CountedCode? Code { get; set; }
        public CountedCode? Second { get; set; }
    }

    [Fact]
    public void AConversionRegisteredForAMemberRunsOncePerValue()
    {
        Execute("create table CountedRows (Code text, Second text)");
        int before = Volatile.Read(ref s_conversions);

        _connection.BulkInsert("CountedRows", Enumerable.Range(0, 10).Select(i => new Counted { Code = new CountedCode("c" + i), Second = i % 2 == 0 ? null : new CountedCode("s" + i) }));

        // Ten first values and five second ones, however often the writer asks for them.
        Assert.Equal(15, Volatile.Read(ref s_conversions) - before);
        AssertRows(Raw("select Code, Second from CountedRows where rowid = 2"), ["counted:c1", "counted:s1"]);
    }

    private static DbDataReader ObjectsAsRows<T>(IEnumerable<T> rows)
    {
        Type type = typeof(Csv).Assembly.GetType("IsomerAce.Data.ObjectReader`1")!.MakeGenericType(typeof(T));
        return (DbDataReader)Activator.CreateInstance(type, rows)!;
    }

    [Fact]
    public void TheObjectReaderGivesDbNullForNullAndConvertsOncePerRow()
    {
        int before = Volatile.Read(ref s_conversions);
        using DbDataReader reader = ObjectsAsRows(new List<Counted> { new() { Code = new CountedCode("a") }, new() });

        Assert.True(reader.Read());
        Assert.False(reader.IsDBNull(0));
        Assert.Equal("counted:a", reader.GetValue(0));
        Assert.Equal("counted:a", reader.GetFieldValue<object>(0));
        Assert.Throws<InvalidCastException>(() => reader.GetFieldValue<string>(0));
        Assert.True(reader.IsDBNull(1));
        Assert.Same(DBNull.Value, reader.GetFieldValue<object>(1));
        Assert.Same(DBNull.Value, reader.GetValue(1));
        Assert.Equal(1, Volatile.Read(ref s_conversions) - before);

        Assert.True(reader.Read());
        Assert.True(reader.IsDBNull(0));
        Assert.Same(DBNull.Value, reader.GetFieldValue<object>(0));
        Assert.Equal(1, Volatile.Read(ref s_conversions) - before);
    }

    [Fact]
    public void AMemberHiddenWithNewIsOneColumnOfTheObjectReader()
    {
        using DbDataReader reader = ObjectsAsRows(new List<HidingProperty> { new() { Id = 5, Name = "x" } });

        Assert.Equal(2, reader.FieldCount);
        Assert.True(reader.Read());
        Assert.Equal(5, reader.GetInt32(reader.GetOrdinal("Id")));
    }
}
