using IsomerAce.Data;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace IsomerAce.IntegrationTests;

/// <summary>
/// Bulk insert on SQL Server: objects, a reader and CSV into a temporary table.
/// Needs a server: the connection string comes from the environment variable
/// ISOMERACE_SQLSERVER, and defaults as in <see cref="SqlServerTests"/>.
/// </summary>
public sealed class BulkSqlServerTests : IDisposable
{
    private sealed class Item
    {
        public long Big { get; set; }
        public decimal Amount { get; set; }
        public bool Flag { get; set; }
        public DateTime Moment { get; set; }
        public Guid Reference { get; set; }
        public string? Name { get; set; }
        public string? Note { get; set; }
        public int? Maybe { get; set; }
    }

    private sealed class ItemWithId
    {
        public int Id { get; set; }
        public long Big { get; set; }
        public string? Name { get; set; }
    }

    private sealed class Stored
    {
        public int Id { get; set; }
        public long Big { get; set; }
        public decimal Amount { get; set; }
        public bool Flag { get; set; }
        public DateTime Moment { get; set; }
        public Guid Reference { get; set; }
        public string? Name { get; set; }
        public string? Note { get; set; }
        public int? Maybe { get; set; }
    }

    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("ISOMERACE_SQLSERVER")
        ?? "Server=.;Database=tempdb;Integrated Security=true;TrustServerCertificate=true";

    private static readonly Guid FirstReference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");
    private static readonly Guid SecondReference = Guid.Parse("0a3c9c1e-5f27-4d1e-8c55-1d7e5b8f2a40");
    private static readonly DateTime FirstMoment = new(2011, 9, 8, 13, 1, 56);
    private static readonly DateTime SecondMoment = new(2026, 12, 15, 0, 0, 0);

    private readonly SqlConnection _connection = new(ConnectionString);

    /// <summary>A second connection holds the rows to copy: a reader keeps its connection busy.</summary>
    private readonly SqlConnection _source = new(ConnectionString);

    public BulkSqlServerTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table #Bulk (
                Id int identity(1, 1) primary key, Big bigint, Amount decimal(18, 4), Flag bit, Moment datetime2,
                Reference uniqueidentifier, Name nvarchar(50), Note nvarchar(50) null, Maybe int null);
            """);
        _source.Open();
        _source.Execute("""
            create table #BulkSource (
                Id int identity(1, 1) primary key, Big bigint, Amount decimal(18, 4), Flag bit, Moment datetime2,
                Reference uniqueidentifier, Name nvarchar(50), Note nvarchar(50) null, Maybe int null);
            """);
    }

    public void Dispose()
    {
        _connection.Dispose();
        _source.Dispose();
    }

    private static List<Item> Items() =>
    [
        new() { Big = 9_000_000_000, Amount = 149.9012m, Flag = true, Moment = FirstMoment, Reference = FirstReference, Name = "Ærlig æble", Note = null, Maybe = 5 },
        new() { Big = -3, Amount = 0m, Flag = false, Moment = SecondMoment, Reference = SecondReference, Name = "Saw", Note = "sharp", Maybe = null },
    ];

    private List<Stored> Rows(string table = "#Bulk")
        => [.. _connection.Query<Stored>($"select * from {table} order by id")];

    private static void AssertItems(List<Stored> rows)
    {
        Assert.Equal(2, rows.Count);
        Assert.Equal(9_000_000_000, rows[0].Big);
        Assert.Equal(149.9012m, rows[0].Amount);
        Assert.True(rows[0].Flag);
        Assert.Equal(FirstMoment, rows[0].Moment);
        Assert.Equal(FirstReference, rows[0].Reference);
        Assert.Equal("Ærlig æble", rows[0].Name);
        Assert.Null(rows[0].Note);
        Assert.Equal(5, rows[0].Maybe);
        Assert.Equal(-3, rows[1].Big);
        Assert.False(rows[1].Flag);
        Assert.Equal(SecondMoment, rows[1].Moment);
        Assert.Equal("sharp", rows[1].Note);
        Assert.Null(rows[1].Maybe);
        Assert.True(rows[0].Id > 0 && rows[1].Id > rows[0].Id);
    }

    private void FillSource()
    {
        foreach (Item item in Items())
        {
            _source.Execute(
                "insert into #BulkSource (big, amount, flag, moment, reference, name, note, maybe) values (@Big, @Amount, @Flag, @Moment, @Reference, @Name, @Note, @Maybe)",
                item);
        }
    }

    private const string CsvText = "Big,Amount,Flag,Moment,Reference,Name,Note,Maybe\n"
        + "9000000000,149.9012,true,2011-09-08T13:01:56,7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11,\"Ærlig æble\",,5\n"
        + "-3,0,false,2026-12-15,0a3c9c1e-5f27-4d1e-8c55-1d7e5b8f2a40,Saw,sharp,\n";

    private static MemoryStream CsvStream() => new(new UTF8Encoding(false).GetBytes(CsvText));

    [Fact]
    public void ObjectsAreInserted()
    {
        Assert.Equal(2, _connection.BulkInsert("#Bulk", Items()));
        AssertItems(Rows());
    }

    [Fact]
    public void AReaderIsInserted()
    {
        FillSource();
        using DbCommand command = _source.CreateCommand();
        command.CommandText = "select big, amount, flag, moment, reference, name, note, maybe from #BulkSource order by id";
        using DbDataReader reader = command.ExecuteReader();

        Assert.Equal(2, _connection.BulkInsert("#Bulk", reader));
        reader.Close();
        AssertItems(Rows());
    }

    [Fact]
    public void CsvIsStreamedIntoTheTable()
    {
        using CsvReader csv = Csv.From(CsvStream()).Open();

        Assert.Equal(2, _connection.BulkInsert("#Bulk", csv));
        AssertItems(Rows());
    }

    [Fact]
    public void ManyCsvRowsAreStreamedIntoTheTable()
    {
        const int Count = 100_000;
        MemoryStream stream = new();
        using (StreamWriter writer = new(stream, new UTF8Encoding(false), 4096, leaveOpen: true))
        {
            writer.WriteLine("Big,Amount,Flag,Moment,Reference,Name,Note,Maybe");
            for (int i = 0; i < Count; i++)
            {
                writer.WriteLine($"{i},{i}.25,{(i % 2 == 0 ? "true" : "false")},2020-01-01T00:00:00,{Guid.Empty},\"n, {i}\",,{i}");
            }
        }

        stream.Position = 0;
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal(Count, _connection.BulkInsert("#Bulk", csv));
        Assert.Equal(Count, _connection.ExecuteScalar<int>("select count(*) from #Bulk"));
        Assert.Equal("n, 4242", _connection.ExecuteScalar<string>("select name from #Bulk where big = 4242"));
    }

    [Fact]
    public void AnIdentityColumnIsLeftToTheDatabaseThenKept()
    {
        Assert.Equal(2, _connection.BulkInsert("#Bulk", new List<ItemWithId>
        {
            new() { Id = 100, Big = 1, Name = "a" },
            new() { Id = 200, Big = 2, Name = "b" },
        }));
        Assert.Equal([1, 2], Rows().Select(row => row.Id));

        _connection.Execute("delete from #Bulk");
        Assert.Equal(2, _connection.BulkInsert("#Bulk", new List<ItemWithId>
        {
            new() { Id = 100, Big = 1, Name = "a" },
            new() { Id = 200, Big = 2, Name = "b" },
        }, keepIdentity: true));
        Assert.Equal([100, 200], Rows().Select(row => row.Id));
    }

    [Fact]
    public void ASourceColumnWithoutADestinationIsAnError()
    {
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("Big,Missing\n1,2\n"))).Open();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("#Bulk", csv));

        Assert.Contains("Missing", error.Message);
    }

    [Fact]
    public void AGivenTransactionThatIsRolledBackLeavesNothing()
    {
        using (DbTransaction transaction = _connection.BeginTransaction())
        {
            Assert.Equal(2, _connection.BulkInsert("#Bulk", Items(), transaction));
            Assert.Equal(2, Count(transaction));
            transaction.Rollback();
        }

        Assert.Empty(Rows());

        using (DbTransaction transaction = _connection.BeginTransaction())
        {
            _connection.BulkInsert("#Bulk", Items(), transaction);
            transaction.Commit();
        }

        Assert.Equal(2, Rows().Count);
    }

    private int Count(DbTransaction transaction)
    {
        using DbCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select count(*) from #Bulk";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    [Fact]
    public async Task TheAsyncFormsInsertObjectsReadersAndCsv()
    {
        Assert.Equal(2, await _connection.BulkInsertAsync("#Bulk", Items()));
        AssertItems(Rows());
        _connection.Execute("delete from #Bulk");

        FillSource();
#if !NETFRAMEWORK
        await
#endif
        using (DbCommand command = _source.CreateCommand())
        {
            command.CommandText = "select big, amount, flag, moment, reference, name, note, maybe from #BulkSource order by id";
#if !NETFRAMEWORK
            await
#endif
            using DbDataReader reader = await command.ExecuteReaderAsync();
            Assert.Equal(2, await _connection.BulkInsertAsync("#Bulk", reader));
        }

        AssertItems(Rows());
        _connection.Execute("delete from #Bulk");

        await using CsvReader csv = Csv.From(CsvStream()).Open();
        Assert.Equal(2, await _connection.BulkInsertAsync("#Bulk", csv));
        AssertItems(Rows());

        using (DbTransaction transaction = await _connection.BeginTransactionAsync())
        {
            await _connection.BulkInsertAsync("#Bulk", Items(), transaction);
            await transaction.RollbackAsync();
        }

        Assert.Equal(2, Rows().Count);
    }

    // ===== The type matrix, errors, names, size, transactions, cancellation, another server =====

    private static readonly string PostgresConnectionString =
        Environment.GetEnvironmentVariable("ISOMERACE_POSTGRES")
        ?? "Host=localhost;Database=isomerace;Username=isomerace;Password=isomerace";

    private List<object?[]> Raw(string sql, DbConnection? connection = null, DbTransaction? transaction = null)
    {
        using DbCommand command = (connection ?? _connection).CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        using DbDataReader reader = command.ExecuteReader();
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

    private long Count(string table, DbTransaction? transaction = null)
        => Convert.ToInt64(Raw($"select count(*) from {table}", transaction: transaction)[0][0], CultureInfo.InvariantCulture);

    private const string TypesTable = """
        create table #Types (
            Id int identity(1, 1) primary key,
            TInt tinyint null, SInt smallint null, I int null, BInt bigint null, Flag bit null,
            Dec4 decimal(18, 4) null, Mon money null, Flt float null, Rl real null,
            Dt date null, Tm time null, Dtm datetime null, Dtm2 datetime2 null, Dto datetimeoffset null,
            Uid uniqueidentifier null, Ch char(5) null, NCh nchar(5) null, VCh varchar(max) null, NVCh nvarchar(50) null,
            Bin varbinary(max) null,
            Calc as (I * 2),
            RV rowversion,
            WithDefault int not null default 77);
        """;

    private class Typed
    {
        public byte TInt { get; set; }
        public short SInt { get; set; }
        public int I { get; set; }
        public long BInt { get; set; }
        public bool Flag { get; set; }
        public decimal Dec4 { get; set; }
        public decimal Mon { get; set; }
        public double Flt { get; set; }
        public float Rl { get; set; }
        public DateTime Dt { get; set; }
        public TimeSpan Tm { get; set; }
        public DateTime Dtm { get; set; }
        public DateTime Dtm2 { get; set; }
        public DateTimeOffset Dto { get; set; }
        public Guid Uid { get; set; }
        public string? Ch { get; set; }
        public string? NCh { get; set; }
        public string? VCh { get; set; }
        public string? NVCh { get; set; }
        public byte[]? Bin { get; set; }
    }

    private sealed class TypedBack : Typed
    {
        public int Calc { get; set; }
        public int WithDefault { get; set; }
        public byte[]? RV { get; set; }
    }

    private static readonly Guid TypedGuid = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");

    private static readonly string LongText = string.Concat(Enumerable.Repeat("long æøå text ", 20_000));

    private static Typed TypedRow() => new()
    {
        TInt = 200,
        SInt = -30000,
        I = 123456,
        BInt = 9_000_000_000,
        Flag = true,
        Dec4 = 149.9012m,
        Mon = 922.3372m,
        Flt = Math.PI,
        Rl = 1.5f,
        Dt = new DateTime(2026, 1, 2),
        Tm = new TimeSpan(0, 13, 14, 15).Add(TimeSpan.FromTicks(1234567)),
        Dtm = new DateTime(2026, 1, 2, 3, 4, 5, 123),
        Dtm2 = new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234567),
        Dto = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromMinutes(330)).AddTicks(1234567),
        Uid = TypedGuid,
        Ch = "abc",
        NCh = "ÆØÅ",
        VCh = LongText,
        NVCh = "日本語 \U0001F600",
        Bin = [0, 1, 2, 255],
    };

    private static void AssertTyped(TypedBack row)
    {
        Typed expected = TypedRow();
        Assert.Equal(expected.TInt, row.TInt);
        Assert.Equal(expected.SInt, row.SInt);
        Assert.Equal(expected.I, row.I);
        Assert.Equal(expected.BInt, row.BInt);
        Assert.True(row.Flag);
        Assert.Equal(expected.Dec4, row.Dec4);
        Assert.Equal(expected.Mon, row.Mon);
        Assert.Equal(expected.Flt, row.Flt);
        Assert.Equal(expected.Rl, row.Rl);
        Assert.Equal(expected.Dt, row.Dt);
        Assert.Equal(expected.Tm, row.Tm);
        Assert.Equal(expected.Dtm, row.Dtm);
        Assert.Equal(expected.Dtm2, row.Dtm2);
        Assert.Equal(expected.Dto, row.Dto);
        Assert.Equal(expected.Dto.Offset, row.Dto.Offset);
        Assert.Equal(expected.Uid, row.Uid);
        Assert.Equal("abc  ", row.Ch);
        Assert.Equal("ÆØÅ  ", row.NCh);
        Assert.Equal(expected.VCh, row.VCh);
        Assert.Equal(expected.NVCh, row.NVCh);
        Assert.Equal(expected.Bin, row.Bin);

        // The computed column, the row version and the column with a default are the database's.
        Assert.Equal(row.I * 2, row.Calc);
        Assert.Equal(77, row.WithDefault);
        Assert.Equal(8, row.RV!.Length);
        Assert.NotEqual(new byte[8], row.RV);
    }

    [Fact]
    public void ObjectsOfEveryColumnTypeAreWrittenAndReadBackValueByValue()
    {
        _connection.Execute(TypesTable);

        Assert.Equal(1, _connection.BulkInsert("#Types", new[] { TypedRow() }));

        AssertTyped(Assert.Single(_connection.Query<TypedBack>("select * from #Types")));
    }

    [Fact]
    public void CsvTextOfEveryColumnTypeIsWrittenAndReadBackValueByValue()
    {
        _connection.Execute(TypesTable);
        string text = "TInt,SInt,I,BInt,Flag,Dec4,Mon,Flt,Rl,Dt,Tm,Dtm,Dtm2,Dto,Uid,Ch,NCh,VCh,NVCh\n"
            + $"200,-30000,123456,9000000000,true,149.9012,922.3372,{Math.PI.ToString("R", CultureInfo.InvariantCulture)},1.5,2026-01-02,13:14:15.1234567,"
            + "2026-01-02T03:04:05.123,2026-01-02T03:04:05.1234567,2026-01-02T03:04:05.1234567+05:30,"
            + $"{TypedGuid},abc,ÆØÅ,\"{LongText}\",日本語 \U0001F600\n";
        using CsvReader csv = Csv.From(new MemoryStream(new UTF8Encoding(false).GetBytes(text))).Open();

        Assert.Equal(1, _connection.BulkInsert("#Types", csv));

        TypedBack back = Assert.Single(_connection.Query<TypedBack>("select * from #Types"));
        Assert.Null(back.Bin);
        back.Bin = TypedRow().Bin;
        AssertTyped(back);
    }

// Left out on .NET Framework, which has no DateOnly or TimeOnly.
#if NET8_0_OR_GREATER
    private sealed class Modern
    {
        public DateOnly Dt { get; set; }
        public TimeOnly Tm { get; set; }
        public DateTimeOffset Dto { get; set; }
    }

    [Fact]
    public void DateOnlyAndTimeOnlyMembersGoToDateAndTimeColumns()
    {
        _connection.Execute(TypesTable);

        Assert.Equal(1, _connection.BulkInsert("#Types", new List<Modern>
        {
            new() { Dt = new DateOnly(2026, 1, 2), Tm = new TimeOnly(13, 14, 15, 160), Dto = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-7)) },
        }));

        object?[] row = Raw("select Dt, Tm, Dto from #Types")[0];
        Assert.Equal(new DateTime(2026, 1, 2), row[0]);
        Assert.Equal(new TimeSpan(0, 13, 14, 15, 160), row[1]);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-7)), row[2]);
    }
#endif

    private sealed class NullableTyped
    {
        public byte? TInt { get; set; }
        public int? I { get; set; }
        public bool? Flag { get; set; }
        public decimal? Dec4 { get; set; }
        public DateTime? Dtm2 { get; set; }
        public DateTimeOffset? Dto { get; set; }
        public Guid? Uid { get; set; }
        public string? NVCh { get; set; }
        public byte[]? Bin { get; set; }
        public TimeSpan? Tm { get; set; }
    }

    [Fact]
    public void NullsAreWrittenToEveryKindOfColumn()
    {
        _connection.Execute(TypesTable);

        _connection.BulkInsert("#Types", new List<NullableTyped> { new(), new() { I = 5, Uid = TypedGuid } });

        object?[] empty = Raw("select TInt, I, Flag, Dec4, Dtm2, Dto, Uid, NVCh, Bin, Tm, Calc from #Types order by Id")[0];
        Assert.All(empty, value => Assert.Null(value));
        Assert.Equal(2, Count("#Types"));
        Assert.Equal(10, Convert.ToInt32(Raw("select Calc from #Types order by Id")[1][0], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ASourceColumnForAComputedOrRowVersionColumnIsLeftOut()
    {
        _connection.Execute(TypesTable);
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("I,Calc\n21,999\n"))).Open();

        Assert.Equal(1, _connection.BulkInsert("#Types", csv));

        Assert.Equal(42, Convert.ToInt32(Raw("select Calc from #Types")[0][0], CultureInfo.InvariantCulture));
    }

    private sealed class Short
    {
        public string? NVCh { get; set; }
    }

    [Fact]
    public void AValueTooLongForItsColumnWritesNothingAndTheErrorIsTheProvidersOwn()
    {
        _connection.Execute(TypesTable);
        List<Short> rows = [new() { NVCh = "fits" }, new() { NVCh = "fits too" }, new() { NVCh = new string('x', 51) }, new() { NVCh = "never" }];

        Exception error = Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Types", rows));

        Assert.False(error is InvalidCastException or NullReferenceException, error.ToString());
        Assert.Equal(0, Count("#Types"));

        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into #Types (I) values (1)", transaction: transaction);
        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Types", rows, transaction));
        Assert.Equal(1, Count("#Types", transaction));
        transaction.Commit();
        Assert.Equal(1, Count("#Types"));
    }

    private const string StrictTable = "create table #Strict (Id int primary key, Name nvarchar(10) not null, Big bigint check (Big >= 0))";

    private sealed class Strict
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public long Big { get; set; }
    }

    private static List<Strict> StrictRows() =>
    [
        new() { Id = 1, Name = "a", Big = 1 },
        new() { Id = 2, Name = "b", Big = 2 },
        new() { Id = 3, Name = "c", Big = 3 },
        new() { Id = 4, Name = "d", Big = 4 },
        new() { Id = 5, Name = "e", Big = 5 },
    ];

    [Fact]
    public void AConstraintViolationHalfWayWritesNothing()
    {
        _connection.Execute(StrictTable);

        List<Strict> duplicate = StrictRows();
        duplicate[2].Id = 1;
        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Strict", duplicate));
        Assert.Equal(0, Count("#Strict"));

        List<Strict> negative = StrictRows();
        negative[2].Big = -1;
        Exception check = Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Strict", negative));
        Assert.Contains("CHECK", check.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, Count("#Strict"));

        List<Strict> unnamed = StrictRows();
        unnamed[2].Name = null;
        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Strict", unnamed));
        Assert.Equal(0, Count("#Strict"));
    }

    [Fact]
    public void AConstraintViolationInAGivenTransactionLeavesItUsableWithItsEarlierWorkIntact()
    {
        _connection.Execute(StrictTable);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into #Strict values (100, 'early', 1)", transaction: transaction);

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Strict", rows, transaction));

        Assert.Equal(1, Count("#Strict", transaction));
        _connection.Execute("insert into #Strict values (101, 'later', 1)", transaction: transaction);
        transaction.Commit();
        Assert.Equal(2, Count("#Strict"));
    }

    [Fact]
    public async Task AnAsynchronousConstraintViolationWritesNothing()
    {
        _connection.Execute(StrictTable);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        await Assert.ThrowsAnyAsync<Exception>(() => _connection.BulkInsertAsync("#Strict", rows));

        Assert.Equal(0, Count("#Strict"));
    }

    [Fact]
    public void ACheckConstraintOnTheTableIsCheckedByTheCopy()
    {
        _connection.Execute("create table #Checked (V int check (V < 10))");

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Checked", new[] { new { V = 5 }, new { V = 50 } }));

        Assert.Equal(0, Count("#Checked"));
    }

    private sealed class OneInt
    {
        public int V { get; set; }
    }

    /// <summary>A real table of tempdb (or of the connection's database), dropped when the test ends.</summary>
    private void WithTable(string name, string columns, Action action)
    {
        _connection.Execute($"drop table if exists {name}");
        _connection.Execute($"create table {name} ({columns})");
        try
        {
            action();
        }
        finally
        {
            _connection.Execute($"drop table if exists {name}");
        }
    }

    [Fact]
    public void SchemaQualifiedQuotedAndSpacedTableNamesAreUsedAsWritten()
    {
        string database = _connection.ExecuteScalar<string>("select db_name()")!;
        string[] names =
        [
            "dbo.IsomeraceBulkNames",
            "[dbo].[IsomeraceBulkNames]",
            "\"dbo\".\"IsomeraceBulkNames\"",
            "[IsomeraceBulkNames]",
            $"[{database}].dbo.[IsomeraceBulkNames]",
        ];

        WithTable("dbo.IsomeraceBulkNames", "V int", () =>
        {
            foreach (string name in names)
            {
                Assert.Equal(2, _connection.BulkInsert(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
            }

            Assert.Equal(names.Length * 2L, Count("dbo.IsomeraceBulkNames"));
        });

        WithTable("[dbo].[Isomerace Bulk Names]", "[first name] nvarchar(20), [say \"hi\"] int, [a]]b] int", () =>
        {
            using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("first name,\"say \"\"hi\"\"\"\n"))).Open();
            Assert.Equal(0, _connection.BulkInsert("[dbo].[Isomerace Bulk Names]", csv));

            using CsvReader quoted = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("first name,\"say \"\"hi\"\"\",a]b\nAnn,3,4\n"))).Open();
            Assert.Equal(1, _connection.BulkInsert("[dbo].[Isomerace Bulk Names]", quoted));
            Assert.Equal(["Ann", 3, 4], Raw("select [first name], [say \"hi\"], [a]]b] from [dbo].[Isomerace Bulk Names]")[0]);
        });

        _connection.Execute("create table [#Spaced Name] (V int)");
        Assert.Equal(1, _connection.BulkInsert("[#Spaced Name]", new List<OneInt> { new() { V = 1 } }));
    }

    [Fact]
    public void AHostileCsvHeaderIsRefusedAndNothingIsDropped()
    {
        _connection.Execute("create table #Target (Id int, V nvarchar(10))");
        _connection.Execute("insert into #Target values (1, 'kept')");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("Id,\"x]); drop table #Target; --\"\n2,3\n"))).Open();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("#Target", csv));

        Assert.Contains("drop table", error.Message);
        Assert.Equal(1, Count("#Target"));
    }

    [Fact]
    public void ManyCsvRowsHaveTheRightCountAndSums()
    {
        const int Count_ = 100_000;
        MemoryStream stream = new();
        using (StreamWriter writer = new(stream, new UTF8Encoding(false), 4096, leaveOpen: true))
        {
            writer.WriteLine("Big,Amount,Flag,Moment,Reference,Name,Note,Maybe");
            for (int i = 0; i < Count_; i++)
            {
                writer.WriteLine($"{i},{i}.25,{(i % 2 == 0 ? "true" : "false")},2020-01-01T00:00:00,{Guid.Empty},\"n, {i}\",,{i % 7}");
            }
        }

        stream.Position = 0;
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal(Count_, _connection.BulkInsert("#Bulk", csv));

        object?[] sums = Raw("select count(*), sum(cast(Big as bigint)), sum(Amount), sum(cast(Flag as int)), count(Maybe), sum(cast(Maybe as bigint)) from #Bulk")[0];
        long n = Count_;
        Assert.Equal(n, Convert.ToInt64(sums[0], CultureInfo.InvariantCulture));
        Assert.Equal(n * (n - 1) / 2, Convert.ToInt64(sums[1], CultureInfo.InvariantCulture));
        Assert.Equal((n * (n - 1) / 2) + (n * 0.25m), Convert.ToDecimal(sums[2], CultureInfo.InvariantCulture));
        Assert.Equal(n / 2, Convert.ToInt64(sums[3], CultureInfo.InvariantCulture));
        Assert.Equal(n, Convert.ToInt64(sums[4], CultureInfo.InvariantCulture));
        Assert.Equal(Enumerable.Range(0, Count_).Sum(i => (long)(i % 7)), Convert.ToInt64(sums[5], CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ARolledBackTransactionTakesTheRowsOfEveryFormWithIt()
    {
        using (DbTransaction transaction = _connection.BeginTransaction())
        {
            _connection.BulkInsert("#Bulk", Items(), transaction);
            using CsvReader csv = Csv.From(CsvStream()).Open();
            _connection.BulkInsert("#Bulk", csv, transaction);
            await _connection.BulkInsertAsync("#Bulk", Items(), transaction);
            Assert.Equal(6, Count("#Bulk", transaction));
            transaction.Rollback();
        }

        Assert.Equal(0, Count("#Bulk"));
    }

    [Fact]
    public async Task AClosedConnectionIsOpenedForTheCallAndClosedAgain()
    {
        string name = "dbo.IsomeraceBulkClosed";
        _connection.Execute($"drop table if exists {name}");
        _connection.Execute($"create table {name} (V int not null)");
        try
        {
#if !NETFRAMEWORK
            await
#endif
            using SqlConnection closed = new(ConnectionString);

            Assert.Equal(2, closed.BulkInsert(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.Equal(2, await closed.BulkInsertAsync(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
            Assert.Equal(ConnectionState.Closed, closed.State);

            Assert.ThrowsAny<Exception>(() => closed.BulkInsert(name, new List<Strict> { new() }));
            Assert.Equal(ConnectionState.Closed, closed.State);
            await Assert.ThrowsAnyAsync<Exception>(() => closed.BulkInsertAsync("dbo.IsomeraceNoSuchTable", new List<OneInt> { new() }));
            Assert.Equal(ConnectionState.Closed, closed.State);

            Assert.Equal(4, Count(name));
        }
        finally
        {
            _connection.Execute($"drop table if exists {name}");
        }
    }

    private static IEnumerable<OneInt> Counting(int count, Action? at, int when)
    {
        for (int i = 1; i <= count; i++)
        {
            if (i == when)
            {
                at?.Invoke();
            }

            yield return new OneInt { V = i };
        }
    }

    [Fact]
    public async Task CancellingBeforeAndDuringTheWriteWritesNothing()
    {
        string name = "dbo.IsomeraceBulkCancel";
        _connection.Execute($"drop table if exists {name}");
        _connection.Execute($"create table {name} (V int not null)");
        try
        {
            using CancellationTokenSource before = new();
            await before.CancelAsync();
            await Assert.ThrowsAnyAsync<Exception>(
                () => _connection.BulkInsertAsync(name, Counting(1000, null, 0), cancellationToken: before.Token));
            Assert.Equal(0, Count(name));

            using CancellationTokenSource during = new();
            await Assert.ThrowsAnyAsync<Exception>(
                () => _connection.BulkInsertAsync(name, Counting(200_000, during.Cancel, 50_000), cancellationToken: during.Token));
            Assert.Equal(0, Count(name));
        }
        finally
        {
            _connection.Execute($"drop table if exists {name}");
        }
    }

    [Fact]
    public void TriggersOfTheTableFire()
    {
        _connection.Execute("drop table if exists dbo.IsomeraceBulkLog");
        _connection.Execute("drop table if exists dbo.IsomeraceBulkTriggered");
        _connection.Execute("create table dbo.IsomeraceBulkLog (Inserted int not null)");
        _connection.Execute("create table dbo.IsomeraceBulkTriggered (V int not null)");
        _connection.Execute("create trigger dbo.IsomeraceBulkTrigger on dbo.IsomeraceBulkTriggered after insert as insert into dbo.IsomeraceBulkLog select count(*) from inserted");
        try
        {
            Assert.Equal(3, _connection.BulkInsert("dbo.IsomeraceBulkTriggered", new List<OneInt> { new() { V = 1 }, new() { V = 2 }, new() { V = 3 } }));

            Assert.Equal(3, Convert.ToInt32(Raw("select sum(Inserted) from dbo.IsomeraceBulkLog")[0][0], CultureInfo.InvariantCulture));
        }
        finally
        {
            _connection.Execute("drop table if exists dbo.IsomeraceBulkTriggered");
            _connection.Execute("drop table if exists dbo.IsomeraceBulkLog");
        }
    }

    [TwoServersFact]
    public async Task ASourceReaderFromPostgreSqlIsWrittenToSqlServer()
    {
        await using Npgsql.NpgsqlConnection other = new(PostgresConnectionString);
        await other.OpenAsync();
        other.Execute("""
            create temp table origin (
                big bigint, amount numeric(18, 4), flag boolean, moment timestamp, reference uuid, name text, note text, maybe integer)
            """);
        other.Execute("insert into origin values (9000000000, 149.9012, true, '2011-09-08 13:01:56', '7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11', 'Ærlig æble', null, 5)");
        other.Execute("insert into origin values (-3, 0, false, '2026-12-15 00:00:00', '0a3c9c1e-5f27-4d1e-8c55-1d7e5b8f2a40', 'Saw', 'sharp', null)");

#if !NETFRAMEWORK
        await
#endif
        using DbCommand command = other.CreateCommand();
        command.CommandText = "select * from origin order by big desc";
#if !NETFRAMEWORK
        await
#endif
        using DbDataReader reader = await command.ExecuteReaderAsync();

        Assert.Equal(2, await _connection.BulkInsertAsync("#Bulk", reader));

        AssertItems(Rows());
    }

    [TwoServersFact]
    public async Task ASourceReaderFromSqlServerIsWrittenToPostgreSql()
    {
        FillSource();
        await using Npgsql.NpgsqlConnection other = new(PostgresConnectionString);
        await other.OpenAsync();
        other.Execute("""
            create temp table target (
                id serial primary key, big bigint, amount numeric(18, 4), flag boolean, moment timestamp,
                reference uuid, name text, note text, maybe integer)
            """);

#if !NETFRAMEWORK
        await
#endif
        using DbCommand command = _source.CreateCommand();
        command.CommandText = "select big, amount, flag, moment, reference, name, note, maybe from #BulkSource order by id";
#if !NETFRAMEWORK
        await
#endif
        using DbDataReader reader = await command.ExecuteReaderAsync();

        Assert.Equal(2, await other.BulkInsertAsync("target", reader));

        List<Stored> rows = other.Query<Stored>("select * from target order by id");
        AssertItems(rows);
    }

    // ===== Savepoints, refused conversions, wrapping connection classes, timeouts, transaction types =====

    [Fact]
    public async Task ACancelledCallInAGivenTransactionLeavesItsEarlierWorkAndItUsable()
    {
        _connection.Execute("create table #Cancelled (V int not null)");
#if !NETFRAMEWORK
        await
#endif
        using DbTransaction transaction = await _connection.BeginTransactionAsync();
        _connection.Execute("insert into #Cancelled values (-1)", transaction: transaction);
        using CancellationTokenSource during = new();

        await Assert.ThrowsAnyAsync<Exception>(
            () => _connection.BulkInsertAsync("#Cancelled", Counting(200_000, during.Cancel, 50_000), transaction, cancellationToken: during.Token));

        Assert.Equal(1, Count("#Cancelled", transaction));
        _connection.Execute("insert into #Cancelled values (-2)", transaction: transaction);
        await transaction.CommitAsync();
        Assert.Equal([-2, -1], Raw("select V from #Cancelled order by V").Select(row => Convert.ToInt32(row[0], CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void AFailedRowInAGivenTransactionLeavesNothingOfTheFailedCallAndTheTransactionCommits()
    {
        _connection.Execute(StrictTable);
        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into #Strict values (100, 'early', 1)", transaction: transaction);
        List<Strict> rows = StrictRows();
        rows[3].Big = -1;

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("#Strict", rows, transaction));

        Assert.Equal([100], Raw("select Id from #Strict order by Id", transaction: transaction).Select(row => Convert.ToInt32(row[0], CultureInfo.InvariantCulture)));
        _connection.BulkInsert("#Strict", StrictRows().Take(2), transaction);
        transaction.Commit();
        Assert.Equal([1, 2, 100], Raw("select Id from #Strict order by Id").Select(row => Convert.ToInt32(row[0], CultureInfo.InvariantCulture)));
    }

    private sealed class WithMoment
    {
        public DateTime V { get; set; }
    }

    [Fact]
    public void ASourceColumnThatCanNeverBeConvertedIsRefusedBeforeAnythingIsWritten()
    {
        _connection.Execute("create table #Refused (V int not null)");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => _connection.BulkInsert("#Refused", new List<WithMoment> { new() { V = DateTime.Now } }));

        Assert.Contains("'V' (DateTime)", error.Message);
        Assert.Contains("'V' (Int32)", error.Message);
        Assert.Equal(0, Count("#Refused"));
    }

    [Fact]
    public void AValueThatFailsToConvertInACsvFileIsADataExceptionNamingBothColumnsAndTheLine()
    {
        _connection.Execute("create table #Converted (V int not null)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("v\n1\n2\nabc\n"))).Open();

        DataException error = Assert.Throws<DataException>(() => _connection.BulkInsert("#Converted", csv));

        Assert.Contains("'v'", error.Message);
        Assert.Contains("'V'", error.Message);
        Assert.Contains("Line 4", error.Message);
        Assert.Equal(0, Count("#Converted"));
    }

    [Fact]
    public async Task AConnectionClassThatWrapsASqlConnectionWritesObjectsAndCsvInEveryForm()
    {
        using WrappedConnection wrapper = new(_connection);

        Assert.Equal(2, wrapper.BulkInsert("#Bulk", Items()));
        AssertItems(Rows());
        _connection.Execute("delete from #Bulk");

        Assert.Equal(2, await wrapper.BulkInsertAsync("#Bulk", Items()));
        AssertItems(Rows());
        _connection.Execute("delete from #Bulk");

        using (CsvReader csv = Csv.From(CsvStream()).Open())
        {
            Assert.Equal(2, wrapper.BulkInsert("#Bulk", csv));
        }

        AssertItems(Rows());
        _connection.Execute("delete from #Bulk");

        await using CsvReader asyncCsv = Csv.From(CsvStream()).Open();
        Assert.Equal(2, await wrapper.BulkInsertAsync("#Bulk", asyncCsv));
        AssertItems(Rows());
    }

    [Fact]
    public void AnIdentityColumnBehindAWrapperIsLeftToTheDatabaseAndKeepingItIsTheServersToRefuse()
    {
        using WrappedConnection wrapper = new(_connection);
        List<ItemWithId> rows = [new() { Id = 100, Big = 1, Name = "a" }, new() { Id = 200, Big = 2, Name = "b" }];

        // Left to the database: the identity values come from the server.
        Assert.Equal(2, wrapper.BulkInsert("#Bulk", rows));
        Assert.Equal([1, 2], Rows().Select(row => row.Id));
        _connection.Execute("delete from #Bulk");

        // An insert statement cannot write an identity column unless the session allows it:
        // the server's error comes through, and nothing is written.
        SqlException error = Assert.Throws<SqlException>(() => wrapper.BulkInsert("#Bulk", rows, keepIdentity: true));
        Assert.Contains("IDENTITY_INSERT", error.Message);
        Assert.Equal(0, Count("#Bulk"));

        _connection.Execute("set identity_insert #Bulk on");
        Assert.Equal(2, wrapper.BulkInsert("#Bulk", rows, keepIdentity: true));
        Assert.Equal([100, 200], Rows().Select(row => row.Id));
    }

    [Fact]
    public void AWrappedConnectionRollsBackAFailedCallInsideAGivenTransaction()
    {
        _connection.Execute(StrictTable);
        using WrappedConnection wrapper = new(_connection);
        using DbTransaction transaction = wrapper.BeginTransaction();
        wrapper.Execute("insert into #Strict values (100, 'early', 1)", transaction: transaction);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        Assert.ThrowsAny<Exception>(() => wrapper.BulkInsert("#Strict", rows, transaction));

        Assert.Equal(1, Count("#Strict", transaction));
        transaction.Commit();
        Assert.Equal(1, Count("#Strict"));
    }

    [Fact]
    public void ATransactionOfAnotherClassThanTheProvidersIsAnArgumentExceptionNamingTransaction()
    {
        using DbTransaction real = _connection.BeginTransaction();
        using WrappedTransaction foreign = new(real);

        ArgumentException error = Assert.Throws<ArgumentException>(() => _connection.BulkInsert("#Bulk", Items(), foreign));

        Assert.Equal("transaction", error.ParamName);
        Assert.Contains("SqlTransaction", error.Message);
        Assert.Equal(0, Count("#Bulk", real));
        real.Rollback();
    }

    [Fact]
    public void ACommandTimeoutOfZeroOrNullIsNotTheProvidersDefaultOfThirtySecondsAndANumberIsAnUpperLimit()
    {
        string slow = "dbo.IsomeraceBulkSlow";
        _connection.Execute($"drop table if exists {slow}");
        _connection.Execute($"create table {slow} (V int not null)");
        _connection.Execute($"create trigger dbo.IsomeraceBulkSlowTrigger on {slow} after insert as waitfor delay '00:00:02'");
        try
        {
            // A limit shorter than the work stops it, and nothing stays.
            Assert.ThrowsAny<Exception>(() => _connection.BulkInsert(slow, new List<OneInt> { new() { V = 1 } }, commandTimeout: 1));
            Assert.Equal(0, Count(slow));

            // No limit when the timeout is zero, and none other than the server's own when it is null.
            Assert.Equal(1, _connection.BulkInsert(slow, new List<OneInt> { new() { V = 2 } }, commandTimeout: 0));
            Assert.Equal(1, _connection.BulkInsert(slow, new List<OneInt> { new() { V = 3 } }));
            Assert.Equal(1, _connection.BulkInsert(slow, new List<OneInt> { new() { V = 4 } }, commandTimeout: 30));
            Assert.Equal(3, Count(slow));
        }
        finally
        {
            _connection.Execute($"drop table if exists {slow}");
        }
    }

    [SlowFact]
    public async Task ACopyThatTakesLongerThanThirtySecondsIsNotStoppedWhenTheTimeoutIsNullOrZero()
    {
        string[] names = ["dbo.IsomeraceBulkLongA", "dbo.IsomeraceBulkLongB"];
        foreach (string name in names)
        {
            _connection.Execute($"drop table if exists {name}");
            _connection.Execute($"create table {name} (V int not null)");
            _connection.Execute($"create trigger {name.Replace("dbo.", "dbo.Trigger", StringComparison.Ordinal)} on {name} after insert as waitfor delay '00:00:33'");
        }

        try
        {
            // Both run at once on their own connections: the test takes as long as one.
#if !NETFRAMEWORK
            await
#endif
            using SqlConnection first = new(ConnectionString);
#if !NETFRAMEWORK
            await
#endif
            using SqlConnection second = new(ConnectionString);
            Task<long> withNull = first.BulkInsertAsync(names[0], new List<OneInt> { new() { V = 1 } });
            Task<long> withZero = second.BulkInsertAsync(names[1], new List<OneInt> { new() { V = 1 } }, commandTimeout: 0);

            long[] written = await Task.WhenAll(withNull, withZero);
            Assert.Equal(new long[] { 1, 1 }, written);
            Assert.Equal(1, Count(names[0]));
            Assert.Equal(1, Count(names[1]));
        }
        finally
        {
            foreach (string name in names)
            {
                _connection.Execute($"drop table if exists {name}");
            }
        }
    }
}
