using IsomerAce.Data;
using Microsoft.Data.SqlClient;
using MySqlConnector;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Transactions;

namespace IsomerAce.IntegrationTests;

/// <summary>
/// Bulk insert on MySQL: objects, a reader and CSV into a temporary table.
/// Needs a server: the connection string comes from the environment variable
/// ISOMERACE_MYSQL, and defaults as in <see cref="MySqlTests"/>.
/// </summary>
public sealed class BulkMySqlTests : IDisposable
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
        Environment.GetEnvironmentVariable("ISOMERACE_MYSQL")
        ?? "Server=localhost;Database=isomerace;User ID=isomerace;Password=isomerace";

    private static readonly Guid FirstReference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");
    private static readonly Guid SecondReference = Guid.Parse("0a3c9c1e-5f27-4d1e-8c55-1d7e5b8f2a40");
    private static readonly DateTime FirstMoment = new(2011, 9, 8, 13, 1, 56);
    private static readonly DateTime SecondMoment = new(2026, 12, 15, 0, 0, 0);

    private readonly MySqlConnection _connection = new(ConnectionString);

    /// <summary>A second connection holds the rows to copy: a reader keeps its connection busy.</summary>
    private readonly MySqlConnection _source = new(ConnectionString);

    public BulkMySqlTests()
    {
        _connection.Open();
        _connection.Execute("""
            create temporary table bulk (
                id int auto_increment primary key, big bigint, amount decimal(18, 4), flag bool, moment datetime(6),
                reference char(36), name text, note text, maybe int);
            """);
        _source.Open();
        _source.Execute("""
            create temporary table bulk_source (
                id int auto_increment primary key, big bigint, amount decimal(18, 4), flag bool, moment datetime(6),
                reference char(36), name text, note text, maybe int);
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

    private List<Stored> Rows(string table = "bulk")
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
                "insert into bulk_source (big, amount, flag, moment, reference, name, note, maybe) values (@Big, @Amount, @Flag, @Moment, @Reference, @Name, @Note, @Maybe)",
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
        Assert.Equal(2, _connection.BulkInsert("bulk", Items()));
        AssertItems(Rows());
    }

    [Fact]
    public void AReaderIsInserted()
    {
        FillSource();
        using DbCommand command = _source.CreateCommand();
        command.CommandText = "select big, amount, flag, moment, reference, name, note, maybe from bulk_source order by id";
        using DbDataReader reader = command.ExecuteReader();

        Assert.Equal(2, _connection.BulkInsert("bulk", reader));
        reader.Close();
        AssertItems(Rows());
    }

    [Fact]
    public void CsvIsStreamedIntoTheTable()
    {
        using CsvReader csv = Csv.From(CsvStream()).Open();

        Assert.Equal(2, _connection.BulkInsert("bulk", csv));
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

        Assert.Equal(Count, _connection.BulkInsert("bulk", csv));
        Assert.Equal(Count, _connection.ExecuteScalar<int>("select count(*) from bulk"));
        Assert.Equal("n, 4242", _connection.ExecuteScalar<string>("select name from bulk where big = 4242"));
    }

    [Fact]
    public void AnIdentityColumnIsLeftToTheDatabaseThenKept()
    {
        Assert.Equal(2, _connection.BulkInsert("bulk", new List<ItemWithId>
        {
            new() { Id = 100, Big = 1, Name = "a" },
            new() { Id = 200, Big = 2, Name = "b" },
        }));
        Assert.Equal([1, 2], Rows().Select(row => row.Id));

        _connection.Execute("delete from bulk");
        Assert.Equal(2, _connection.BulkInsert("bulk", new List<ItemWithId>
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

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("bulk", csv));

        Assert.Contains("Missing", error.Message);
    }

    [Fact]
    public void AGivenTransactionThatIsRolledBackLeavesNothing()
    {
        using (DbTransaction transaction = _connection.BeginTransaction())
        {
            Assert.Equal(2, _connection.BulkInsert("bulk", Items(), transaction));
            Assert.Equal(2, Count(transaction));
            transaction.Rollback();
        }

        Assert.Empty(Rows());

        using (DbTransaction transaction = _connection.BeginTransaction())
        {
            _connection.BulkInsert("bulk", Items(), transaction);
            transaction.Commit();
        }

        Assert.Equal(2, Rows().Count);
    }

    private int Count(DbTransaction transaction)
    {
        using DbCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "select count(*) from bulk";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    [Fact]
    public async Task TheAsyncFormsInsertObjectsReadersAndCsv()
    {
        Assert.Equal(2, await _connection.BulkInsertAsync("bulk", Items()));
        AssertItems(Rows());
        _connection.Execute("delete from bulk");

        FillSource();
#if !NETFRAMEWORK
        await
#endif
        using (DbCommand command = _source.CreateCommand())
        {
            command.CommandText = "select big, amount, flag, moment, reference, name, note, maybe from bulk_source order by id";
#if !NETFRAMEWORK
            await
#endif
            using DbDataReader reader = await command.ExecuteReaderAsync();
            Assert.Equal(2, await _connection.BulkInsertAsync("bulk", reader));
        }

        AssertItems(Rows());
        _connection.Execute("delete from bulk");

        await using CsvReader csv = Csv.From(CsvStream()).Open();
        Assert.Equal(2, await _connection.BulkInsertAsync("bulk", csv));
        AssertItems(Rows());

        using (DbTransaction transaction = await _connection.BeginTransactionAsync())
        {
            await _connection.BulkInsertAsync("bulk", Items(), transaction);
            await transaction.RollbackAsync();
        }

        Assert.Equal(2, Rows().Count);
    }

    // ===== The type matrix, errors, names, size, transactions, cancellation, another server =====

    private static readonly string SqlServerConnectionString =
        Environment.GetEnvironmentVariable("ISOMERACE_SQLSERVER")
        ?? "Server=.;Database=tempdb;Integrated Security=true;TrustServerCertificate=true";

    private List<object?[]> Raw(string sql, DbTransaction? transaction = null)
    {
        using DbCommand command = _connection.CreateCommand();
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
        => Convert.ToInt64(Raw($"select count(*) from {table}", transaction)[0][0], CultureInfo.InvariantCulture);

    private static readonly Guid TypedGuid = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");

    private static readonly string LongText = string.Concat(Enumerable.Repeat("long æøå text ", 20_000));

    private const string TypesTable = """
        create temporary table types (
            id int auto_increment primary key,
            small smallint, num int, big bigint, tiny tinyint unsigned, huge bigint unsigned, flag bool, bits bit(8),
            amount decimal(18, 4), rl float, dbl double,
            day date, clock time(6), stamp datetime(6), stamped timestamp(6) null, ref char(36), txt longtext, vc varchar(50), ch char(5),
            size enum('small', 'large'), marks set('red', 'blue'), yr year,
            data longblob, doc json,
            twice int generated always as (num * 2) stored,
            thrice int as (num * 3) virtual,
            fallback int not null default 77)
        """;

    private enum Size
    {
        Small,
        Large,
    }

    private class Typed
    {
        public short Small { get; set; }
        public int Num { get; set; }
        public long Big { get; set; }
        public byte Tiny { get; set; }
        public ulong Huge { get; set; }
        public bool Flag { get; set; }
        public ulong Bits { get; set; }
        public decimal Amount { get; set; }
        public float Rl { get; set; }
        public double Dbl { get; set; }
        public DateTime Day { get; set; }
        public TimeSpan Clock { get; set; }
        public DateTime Stamp { get; set; }
        public DateTime Stamped { get; set; }
        public Guid Ref { get; set; }
        public string? Txt { get; set; }
        public string? Vc { get; set; }
        public string? Ch { get; set; }
        public Size Size { get; set; }
        public string? Marks { get; set; }
        public int Yr { get; set; }
        public byte[]? Data { get; set; }
        public string? Doc { get; set; }
    }

    private sealed class TypedBack : Typed
    {
        public int Twice { get; set; }
        public int Thrice { get; set; }
        public int Fallback { get; set; }
    }

    private static Typed TypedRow() => new()
    {
        Small = -30000,
        Num = 123456,
        Big = 9_000_000_000,
        Tiny = 200,
        Huge = ulong.MaxValue,
        Flag = true,
        Bits = 0b1010_1010,
        Amount = 149.9012m,
        Rl = 1.5f,
        Dbl = Math.PI,
        Day = new DateTime(2026, 1, 2),
        Clock = new TimeSpan(0, 13, 14, 15).Add(TimeSpan.FromTicks(1234560)),
        Stamp = new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234560),
        Stamped = new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234560),
        Ref = TypedGuid,
        Txt = LongText,
        Vc = "日本語 \U0001F600",
        Ch = "abc",
        Size = Size.Large,
        Marks = "red,blue",
        Yr = 2026,
        Data = [0, 1, 2, 255],
        Doc = "{\"a\": 1, \"b\": [1, 2]}",
    };

    private static void AssertTyped(TypedBack row, bool withBlob)
    {
        Typed expected = TypedRow();
        Assert.Equal(expected.Small, row.Small);
        Assert.Equal(expected.Num, row.Num);
        Assert.Equal(expected.Big, row.Big);
        Assert.Equal(expected.Tiny, row.Tiny);
        Assert.Equal(expected.Huge, row.Huge);
        Assert.True(row.Flag);
        Assert.Equal(expected.Bits, row.Bits);
        Assert.Equal(expected.Amount, row.Amount);
        Assert.Equal(expected.Rl, row.Rl);
        Assert.Equal(expected.Dbl, row.Dbl);
        Assert.Equal(expected.Day, row.Day);
        Assert.Equal(expected.Clock, row.Clock);
        Assert.Equal(expected.Stamp, row.Stamp);
        Assert.Equal(expected.Stamped, row.Stamped);
        Assert.Equal(expected.Ref, row.Ref);
        Assert.Equal(expected.Txt, row.Txt);
        Assert.Equal(expected.Vc, row.Vc);
        Assert.Equal(expected.Ch, row.Ch);
        Assert.Equal(expected.Size, row.Size);
        Assert.Equal(expected.Marks, row.Marks);
        Assert.Equal(expected.Yr, row.Yr);

        if (withBlob)
        {
            Assert.Equal(expected.Data, row.Data);
        }

        // The generated columns and the column with a default are the database's.
        Assert.Equal(row.Num * 2, row.Twice);
        Assert.Equal(row.Num * 3, row.Thrice);
        Assert.Equal(77, row.Fallback);
    }

    [Fact]
    public void ObjectsOfEveryColumnTypeAreWrittenAndReadBackValueByValue()
    {
        _connection.Execute(TypesTable);

        Assert.Equal(1, _connection.BulkInsert("types", new[] { TypedRow() }));

        TypedBack back = Assert.Single(_connection.Query<TypedBack>("select * from types"));
        AssertTyped(back, withBlob: true);
        Assert.Equal(1, Convert.ToInt32(Raw("select doc->>'$.a' from types")[0][0], CultureInfo.InvariantCulture));
        Assert.Equal(1, Count("types"));
    }

    [Fact]
    public void CsvTextOfEveryColumnTypeIsWrittenAndReadBackValueByValue()
    {
        _connection.Execute(TypesTable);
        string text = "Small,Num,Big,Tiny,Huge,Flag,Bits,Amount,Rl,Dbl,Day,Clock,Stamp,Stamped,Ref,Txt,Vc,Ch,Size,Marks,Yr,Doc\n"
            + $"-30000,123456,9000000000,200,{ulong.MaxValue},true,170,149.9012,1.5,{Math.PI.ToString("R", CultureInfo.InvariantCulture)},2026-01-02,13:14:15.123456,"
            + "2026-01-02T03:04:05.123456,2026-01-02 03:04:05.123456,"
            + $"{TypedGuid},\"{LongText}\",日本語 \U0001F600,abc,Large,\"red,blue\",2026,\"{{\"\"a\"\": 1, \"\"b\"\": [1, 2]}}\"\n";
        using CsvReader csv = Csv.From(new MemoryStream(new UTF8Encoding(false).GetBytes(text))).Open();

        Assert.Equal(1, _connection.BulkInsert("types", csv));

        AssertTyped(Assert.Single(_connection.Query<TypedBack>("select * from types")), withBlob: false);
        Assert.Equal(1, Convert.ToInt32(Raw("select doc->>'$.a' from types")[0][0], CultureInfo.InvariantCulture));
    }

    private sealed class Moments
    {
        public DateTimeOffset Moment { get; set; }
        public DateTimeOffset? Stamped { get; set; }
    }

    [Fact]
    public async Task ADateTimeOffsetGoesIntoADatetimeAndATimestampAsUtcAndIsReadBackAsTheSameMoment()
    {
        _connection.Execute("create temporary table moments (moment datetime(6), stamped timestamp(6) null)");
        DateTimeOffset moment = new(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(5));
        List<Moments> rows = [new() { Moment = moment, Stamped = moment }, new() { Moment = moment }];

        Assert.Equal(2, _connection.BulkInsert("moments", rows));
        Assert.Equal(2, await _connection.BulkInsertAsync("moments", rows));

        Assert.Equal(moment.UtcDateTime.Ticks, ((DateTime)Raw("select moment from moments")[0][0]!).Ticks);
        Assert.Equal(moment.UtcDateTime.Ticks, ((DateTime)Raw("select stamped from moments")[0][0]!).Ticks);

        // As a parameter of one insert writes it.
        _connection.Execute("insert into moments values (@Moment, @Stamped)", rows[0]);
        List<Moments> back = _connection.Query<Moments>("select * from moments");
        Assert.Equal(5, back.Count);
        Assert.All(back, row => Assert.Equal(moment.UtcDateTime, row.Moment));
        Assert.Equal(3, back.Count(row => row.Stamped == moment));
        Assert.Equal(2, back.Count(row => row.Stamped == null));
    }

// Left out on .NET Framework, which has no DateOnly or TimeOnly.
#if NET8_0_OR_GREATER
    private sealed class Modern
    {
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
    }

    [Fact]
    public void DateOnlyAndTimeOnlyMembersGoToDateAndTimeColumns()
    {
        _connection.Execute(TypesTable);

        Assert.Equal(1, _connection.BulkInsert("types", new List<Modern> { new() { Day = new DateOnly(2026, 1, 2), Clock = new TimeOnly(13, 14, 15, 160) } }));

        object?[] row = Raw("select day, clock from types")[0];
        Assert.Equal(new DateOnly(2026, 1, 2), row[0] is DateTime day ? DateOnly.FromDateTime(day) : (DateOnly)row[0]!);
        Assert.Equal(new TimeOnly(13, 14, 15, 160), row[1] is TimeSpan clock ? TimeOnly.FromTimeSpan(clock) : (TimeOnly)row[1]!);
    }
#endif

    private sealed class NullableTyped
    {
        public short? Small { get; set; }
        public int? Num { get; set; }
        public bool? Flag { get; set; }
        public decimal? Amount { get; set; }
        public DateTime? Stamp { get; set; }
        public Guid? Ref { get; set; }
        public string? Txt { get; set; }
        public byte[]? Data { get; set; }
        public Size? Size { get; set; }
        public TimeSpan? Clock { get; set; }
        public string? Doc { get; set; }
    }

    [Fact]
    public void NullsAreWrittenToEveryKindOfColumn()
    {
        _connection.Execute(TypesTable);

        _connection.BulkInsert("types", new List<NullableTyped> { new(), new() { Num = 5, Ref = TypedGuid } });

        object?[] empty = Raw("select small, num, flag, amount, stamp, ref, txt, data, size, clock, doc, twice from types order by id")[0];
        Assert.All(empty, value => Assert.Null(value));
        Assert.Equal(10, Convert.ToInt32(Raw("select twice from types order by id")[1][0], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void AnAutoIncrementColumnIsLeftToTheDatabaseUnlessKeepIdentityIsTrueAndThenAZeroIsStillNumbered()
    {
        _connection.Execute("create temporary table numbered (id int auto_increment primary key, name text)");
        List<IdName> rows = [new() { Id = 100, Name = "a" }, new() { Id = 200, Name = "b" }];

        Assert.Equal(2, _connection.BulkInsert("numbered", rows));
        Assert.Equal([1, 2], Raw("select id from numbered order by id").Select(row => row[0]));

        Assert.Equal(2, _connection.BulkInsert("numbered", rows, keepIdentity: true));
        Assert.Equal([1, 2, 100, 200], Raw("select id from numbered order by id").Select(row => row[0]));

        // A zero asks MySQL for the next number, unless the session says it does not.
        Assert.Equal(1, _connection.BulkInsert("numbered", new List<IdName> { new() { Id = 0, Name = "c" } }, keepIdentity: true));
        Assert.Equal(201, Raw("select id from numbered where name = 'c'")[0][0]);

        _connection.Execute("set session sql_mode = concat(@@session.sql_mode, ',NO_AUTO_VALUE_ON_ZERO')");
        Assert.Equal(1, _connection.BulkInsert("numbered", new List<IdName> { new() { Id = 0, Name = "d" } }, keepIdentity: true));
        Assert.Equal(0, Raw("select id from numbered where name = 'd'")[0][0]);
    }

    [Fact]
    public async Task AGeneratedColumnIsNeverWrittenWhateverTheSource()
    {
        _connection.Execute("create temporary table gen (a int, b int as (a * 2) stored, c int as (a * 3) virtual)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("a,b,c\n21,999,999\n"))).Open();
        await using CsvReader again = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("a,b,c\n21,999,999\n"))).Open();

        Assert.Equal(1, _connection.BulkInsert("gen", csv));
        Assert.Equal(1, await _connection.BulkInsertAsync("gen", again));

        Assert.All(Raw("select b, c from gen"), row => Assert.Equal([42, 63], row));
        Assert.Equal(2, Count("gen"));
    }

    [Fact]
    public void AColumnWhoseDefaultIsAnExpressionIsWrittenWhenTheRowsHaveItAndGetsItsDefaultWhenNot()
    {
        // The server describes such a column as DEFAULT_GENERATED: it is not a generated one.
        _connection.Execute("create temporary table defaults (id int, name varchar(50) default (concat('made', '-', 'up')), at datetime default current_timestamp)");

        Assert.Equal(1, _connection.BulkInsert("defaults", new List<IdName> { new() { Id = 1, Name = "given" } }));
        Assert.Equal(1, _connection.BulkInsert("defaults", new[] { new { Id = 2, At = FirstMoment } }));

        Assert.Equal(["given", "made-up"], Raw("select name from defaults order by id").Select(row => row[0]));
        Assert.Equal(FirstMoment, Raw("select at from defaults where id = 2")[0][0]);
    }

    private sealed class IdName
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }

    private sealed class Short
    {
        public string? Vc { get; set; }
        public string? Ch { get; set; }
    }

    [Fact]
    public void AValueTooLongForItsColumnWritesNothingAndTheErrorIsThatOfMySql()
    {
        _connection.Execute(TypesTable);

        MySqlException varchar = Assert.Throws<MySqlException>(() => _connection.BulkInsert("types",
            new List<Short> { new() { Vc = "fits" }, new() { Vc = "fits too" }, new() { Vc = new string('x', 51) }, new() { Vc = "never" } }));
        Assert.Equal("22001", varchar.SqlState);
        Assert.Equal(0, Count("types"));

        MySqlException character = Assert.Throws<MySqlException>(() => _connection.BulkInsert("types",
            new List<Short> { new() { Ch = "fits" }, new() { Ch = "toolong" } }));
        Assert.Equal("22001", character.SqlState);
        Assert.Equal(0, Count("types"));
    }

    private const string StrictTable = "create temporary table strict (id int primary key, name varchar(10) not null, big bigint, check (big >= 0))";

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
        Assert.Equal(1062, Assert.Throws<MySqlException>(() => _connection.BulkInsert("strict", duplicate)).Number);
        Assert.Equal(0, Count("strict"));

        List<Strict> negative = StrictRows();
        negative[2].Big = -1;
        Assert.Equal(3819, Assert.Throws<MySqlException>(() => _connection.BulkInsert("strict", negative)).Number);
        Assert.Equal(0, Count("strict"));

        List<Strict> unnamed = StrictRows();
        unnamed[2].Name = null;
        Assert.Equal(1048, Assert.Throws<MySqlException>(() => _connection.BulkInsert("strict", unnamed)).Number);
        Assert.Equal(0, Count("strict"));
    }

    private sealed class MaybeInt
    {
        public int? V { get; set; }
    }

    [Fact]
    public void WithoutStrictModeANullForANotNullColumnIsItsZeroAmongOtherRowsAndRefusedAlone()
    {
        _connection.Execute("set session sql_mode = ''");
        _connection.Execute("create temporary table loose (v int not null)");

        Assert.Equal(2, _connection.BulkInsert("loose", new List<MaybeInt> { new() { V = 1 }, new() }));
        Assert.Equal([0, 1], Raw("select v from loose order by v").Select(row => row[0]));

        Assert.Equal(1048, Assert.Throws<MySqlException>(() => _connection.BulkInsert("loose", new List<MaybeInt> { new() })).Number);
    }

    [Fact]
    public void AFailureInAGivenTransactionLeavesTheTransactionAsItWasAndUsable()
    {
        _connection.Execute(StrictTable);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into strict values (100, 'early', 1)", transaction: transaction);

        Assert.Throws<MySqlException>(() => _connection.BulkInsert("strict", rows, transaction));

        // The write ran under a savepoint: the error did not abort the transaction.
        Assert.Equal(1, Count("strict", transaction));
        _connection.Execute("insert into strict values (101, 'later', 1)", transaction: transaction);
        transaction.Commit();
        Assert.Equal([100, 101], Raw("select id from strict order by id").Select(row => Convert.ToInt32(row[0], CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task AnAsynchronousConstraintViolationWritesNothing()
    {
        _connection.Execute(StrictTable);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        await Assert.ThrowsAsync<MySqlException>(() => _connection.BulkInsertAsync("strict", rows));

        Assert.Equal(0, Count("strict"));
    }

    private sealed class OneInt
    {
        public int V { get; set; }
    }

    private sealed class OddRow
    {
        [SourceName("First Name")]
        public string? First { get; set; }
    }

    [Fact]
    public void SchemaQualifiedQuotedAndSpacedTableNamesAreUsedAsWritten()
    {
        _connection.Execute("create temporary table plain_names (v int)");
        string database = _connection.Database;
        foreach (string name in new[] { "plain_names", $"{database}.plain_names", "`plain_names`", $"`{database}`.`plain_names`" })
        {
            Assert.Equal(2, _connection.BulkInsert(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
        }

        Assert.Equal(8, Count("plain_names"));

        _connection.Execute("create temporary table `Odd Table` (`First Name` text, `say \"hi\"` int, `a``b` int, id int auto_increment primary key)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("First Name,\"say \"\"hi\"\"\",a`b\nAnn,3,4\n"))).Open();
        Assert.Equal(1, _connection.BulkInsert("`Odd Table`", csv));
        Assert.Equal(["Ann", 3, 4], Raw("select `First Name`, `say \"hi\"`, `a``b` from `Odd Table`")[0]);
        Assert.Equal(1, Raw("select id from `Odd Table`")[0][0]);

        Assert.Equal(1, _connection.BulkInsert($"{database}.`Odd Table`", new List<OddRow> { new() { First = "Bob" } }));
    }

    [Fact]
    public void AHostileCsvHeaderIsRefusedAndNothingIsDropped()
    {
        _connection.Execute("create temporary table target (id int, v text)");
        _connection.Execute("insert into target values (1, 'kept')");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("id,x`); drop table target; -- \n2,3\n"))).Open();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => _connection.BulkInsert("target", csv));

        Assert.Contains("drop table", error.Message);
        Assert.Equal(1, Count("target"));
    }

    [Fact]
    public void ManyCsvRowsHaveTheRightCountAndSums()
    {
        const int Rows_ = 100_000;
        MemoryStream stream = new();
        using (StreamWriter writer = new(stream, new UTF8Encoding(false), 4096, leaveOpen: true))
        {
            writer.WriteLine("Big,Amount,Flag,Moment,Reference,Name,Note,Maybe");
            for (int i = 0; i < Rows_; i++)
            {
                writer.WriteLine($"{i},{i}.25,{(i % 2 == 0 ? "true" : "false")},2020-01-01T00:00:00,{Guid.Empty},\"n, {i}\",,{i % 7}");
            }
        }

        stream.Position = 0;
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal(Rows_, _connection.BulkInsert("bulk", csv));

        object?[] sums = Raw("select count(*), sum(big), sum(amount), count(case when flag then 1 end), count(maybe), sum(maybe) from bulk")[0];
        long n = Rows_;
        Assert.Equal(n, Convert.ToInt64(sums[0], CultureInfo.InvariantCulture));
        Assert.Equal(n * (n - 1) / 2, Convert.ToInt64(sums[1], CultureInfo.InvariantCulture));
        Assert.Equal((n * (n - 1) / 2) + (n * 0.25m), Convert.ToDecimal(sums[2], CultureInfo.InvariantCulture));
        Assert.Equal(n / 2, Convert.ToInt64(sums[3], CultureInfo.InvariantCulture));
        Assert.Equal(n, Convert.ToInt64(sums[4], CultureInfo.InvariantCulture));
        Assert.Equal(Enumerable.Range(0, Rows_).Sum(i => (long)(i % 7)), Convert.ToInt64(sums[5], CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ARolledBackTransactionTakesTheRowsOfEveryFormWithIt()
    {
        using (DbTransaction transaction = _connection.BeginTransaction())
        {
            _connection.BulkInsert("bulk", Items(), transaction);
            using CsvReader csv = Csv.From(CsvStream()).Open();
            _connection.BulkInsert("bulk", csv, transaction);
            await _connection.BulkInsertAsync("bulk", Items(), transaction);
            Assert.Equal(6, Count("bulk", transaction));
            transaction.Rollback();
        }

        Assert.Equal(0, Count("bulk"));
    }

    [Fact]
    public async Task AClosedConnectionIsOpenedForTheCallAndClosedAgain()
    {
        string name = "isomerace_bulk_closed";
        _connection.Execute($"drop table if exists {name}");
        _connection.Execute($"create table {name} (v int not null)");
        try
        {
            await using MySqlConnection closed = new(ConnectionString);

            Assert.Equal(2, closed.BulkInsert(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.Equal(2, await closed.BulkInsertAsync(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
            Assert.Equal(ConnectionState.Closed, closed.State);

            Assert.ThrowsAny<Exception>(() => closed.BulkInsert(name, new List<Strict> { new() }));
            Assert.Equal(ConnectionState.Closed, closed.State);
            await Assert.ThrowsAnyAsync<Exception>(() => closed.BulkInsertAsync("isomerace_no_such_table", new List<OneInt> { new() }));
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
        string name = "isomerace_bulk_cancel";
        _connection.Execute($"drop table if exists {name}");
        _connection.Execute($"create table {name} (v int not null)");
        try
        {
            using CancellationTokenSource before = new();
            await before.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _connection.BulkInsertAsync(name, Counting(1000, null, 0), cancellationToken: before.Token));
            Assert.Equal(0, Count(name));

            using CancellationTokenSource during = new();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _connection.BulkInsertAsync(name, Counting(200_000, during.Cancel, 50_000), cancellationToken: during.Token));
            Assert.Equal(0, Count(name));
        }
        finally
        {
            _connection.Execute($"drop table if exists {name}");
        }
    }

    [TwoServersFact]
    public async Task ASourceReaderFromSqlServerIsWrittenToMySql()
    {
#if !NETFRAMEWORK
        await
#endif
        using SqlConnection other = new(SqlServerConnectionString);
        await other.OpenAsync();
        other.Execute("""
            create table #Origin (
                Big bigint, Amount decimal(18, 4), Flag bit, Moment datetime2, Reference uniqueidentifier, Name nvarchar(50), Note nvarchar(50) null, Maybe int null)
            """);
        other.Execute("insert into #Origin values (9000000000, 149.9012, 1, '2011-09-08T13:01:56', '7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11', N'Ærlig æble', null, 5)");
        other.Execute("insert into #Origin values (-3, 0, 0, '2026-12-15T00:00:00', '0a3c9c1e-5f27-4d1e-8c55-1d7e5b8f2a40', N'Saw', N'sharp', null)");

#if !NETFRAMEWORK
        await
#endif
        using DbCommand command = other.CreateCommand();
        command.CommandText = "select * from #Origin order by Big desc";
#if !NETFRAMEWORK
        await
#endif
        using DbDataReader reader = await command.ExecuteReaderAsync();

        Assert.Equal(2, await _connection.BulkInsertAsync("bulk", reader));

        AssertItems(Rows());
    }

    [TwoServersFact]
    public async Task ASourceReaderFromMySqlIsWrittenToSqlServer()
    {
        FillSource();
#if !NETFRAMEWORK
        await
#endif
        using SqlConnection other = new(SqlServerConnectionString);
        await other.OpenAsync();
        other.Execute("""
            create table #Target (
                Id int identity(1, 1) primary key, Big bigint, Amount decimal(18, 4), Flag bit, Moment datetime2,
                Reference uniqueidentifier, Name nvarchar(50), Note nvarchar(50) null, Maybe int null)
            """);

#if !NETFRAMEWORK
        await
#endif
        using DbCommand command = _source.CreateCommand();
        command.CommandText = "select big, amount, flag, moment, reference, name, note, maybe from bulk_source order by id";
#if !NETFRAMEWORK
        await
#endif
        using DbDataReader reader = await command.ExecuteReaderAsync();

        Assert.Equal(2, await other.BulkInsertAsync("#Target", reader));

        AssertItems(other.Query<Stored>("select * from #Target order by Id"));
    }

    // ===== Savepoints, refused conversions, wrapping and derived connection classes, time kinds, timeouts =====

    [Fact]
    public async Task ACancelledCallInAGivenTransactionLeavesItsEarlierWorkAndItUsable()
    {
        _connection.Execute("create temporary table cancelled (v int not null)");
#if !NETFRAMEWORK
        await
#endif
        using DbTransaction transaction = await _connection.BeginTransactionAsync();
        _connection.Execute("insert into cancelled values (-1)", transaction: transaction);
        using CancellationTokenSource during = new();

        await Assert.ThrowsAnyAsync<Exception>(
            () => _connection.BulkInsertAsync("cancelled", Counting(200_000, during.Cancel, 50_000), transaction, cancellationToken: during.Token));

        Assert.Equal(1, Count("cancelled", transaction));
        _connection.Execute("insert into cancelled values (-2)", transaction: transaction);
        await transaction.CommitAsync();
        Assert.Equal([-2, -1], Raw("select v from cancelled order by v").Select(row => Convert.ToInt32(row[0], CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void AFailedCsvCallInAGivenTransactionLeavesItsEarlierWorkAndItUsable()
    {
        _connection.Execute(StrictTable);
        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into strict values (100, 'early', 1)", transaction: transaction);
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("id,name,big\n1,a,1\n2,b,2\n3,c,x\n"))).Open();

        Assert.ThrowsAny<Exception>(() => _connection.BulkInsert("strict", csv, transaction));

        Assert.Equal(1, Count("strict", transaction));
        _connection.BulkInsert("strict", StrictRows().Take(2), transaction);
        transaction.Commit();
        Assert.Equal([1, 2, 100], Raw("select id from strict order by id").Select(row => Convert.ToInt32(row[0], CultureInfo.InvariantCulture)));
    }

    private sealed class WithMoment
    {
        public DateTime V { get; set; }
    }

    [Fact]
    public void ASourceColumnThatCanNeverBeConvertedIsRefusedBeforeAnythingIsWritten()
    {
        _connection.Execute("create temporary table refused (v int not null)");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => _connection.BulkInsert("refused", new List<WithMoment> { new() { V = DateTime.Now } }));

        Assert.Contains("'V' (DateTime)", error.Message);
        Assert.Contains("'v' (Int32)", error.Message);
        Assert.Equal(0, Count("refused"));
    }

    [Fact]
    public void AValueThatFailsToConvertInACsvFileIsADataExceptionNamingBothColumnsAndTheLine()
    {
        _connection.Execute("create temporary table converted (v int not null)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("V\n1\n2\nabc\n"))).Open();

        DataException error = Assert.Throws<DataException>(() => _connection.BulkInsert("converted", csv));

        Assert.Contains("'V'", error.Message);
        Assert.Contains("'v'", error.Message);
        Assert.Contains("Line 4", error.Message);
        Assert.Equal(0, Count("converted"));
    }

    [Fact]
    public async Task AConnectionClassThatWrapsAMySqlConnectionWritesObjectsAndCsvInEveryForm()
    {
        using WrappedConnection wrapper = new(_connection);

        Assert.Equal(2, wrapper.BulkInsert("bulk", Items()));
        AssertItems(Rows());
        _connection.Execute("delete from bulk");

        Assert.Equal(2, await wrapper.BulkInsertAsync("bulk", Items()));
        AssertItems(Rows());
        _connection.Execute("delete from bulk");

        using (CsvReader csv = Csv.From(CsvStream()).Open())
        {
            Assert.Equal(2, wrapper.BulkInsert("bulk", csv));
        }

        AssertItems(Rows());
        _connection.Execute("delete from bulk");

        await using CsvReader asyncCsv = Csv.From(CsvStream()).Open();
        Assert.Equal(2, await wrapper.BulkInsertAsync("bulk", asyncCsv));
        AssertItems(Rows());
    }

    [Fact]
    public void AnAutoIncrementColumnBehindAWrapperIsLeftToTheDatabaseAndAGeneratedOneIsNotKnownToBeGenerated()
    {
        using WrappedConnection wrapper = new(_connection);

        Assert.Equal(2, wrapper.BulkInsert("bulk", new List<ItemWithId> { new() { Id = 100, Big = 1, Name = "a" }, new() { Id = 200, Big = 2, Name = "b" } }));
        Assert.Equal([1, 2], Rows().Select(row => row.Id));

        // MySQL's own schema result does not say which columns are generated; the library asks the catalog
        // only when the connection's class is a provider's. Behind a wrapper the server refuses the value.
        _connection.Execute("create temporary table gen (a int, b int as (a * 2) stored)");
        Assert.Equal(3105, Assert.Throws<MySqlException>(() => wrapper.BulkInsert("gen", new[] { new { A = 1, B = 9 } })).Number);
        Assert.Equal(1, wrapper.BulkInsert("gen", new[] { new { A = 1 } }));
    }

    [Fact]
    public void AWrappedConnectionTakesTheSavepointOfTheMySqlTransaction()
    {
        _connection.Execute(StrictTable);
        using WrappedConnection wrapper = new(_connection);
        using DbTransaction transaction = wrapper.BeginTransaction();
        wrapper.Execute("insert into strict values (100, 'early', 1)", transaction: transaction);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        Assert.ThrowsAny<Exception>(() => wrapper.BulkInsert("strict", rows, transaction));

        Assert.Equal(1, Count("strict", transaction));
        transaction.Commit();
        Assert.Equal(1, Count("strict"));
    }

    private sealed class Clocks
    {
        public DateTime Dt { get; set; }
        public DateTime Ts { get; set; }
    }

    private const string ClocksTable = "create temporary table clocks (dt datetime(6), ts timestamp(6) null)";

    private static DateTime Moment(DateTimeKind kind) => new DateTime(2026, 7, 1, 12, 30, 15, kind).AddTicks(1234560);

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public async Task AnyKindOfDateTimeIntoADatetimeAndATimestampKeepsItsClock(DateTimeKind kind)
    {
        DateTime value = Moment(kind);
        _connection.Execute(ClocksTable);

        Assert.Equal(1, _connection.BulkInsert("clocks", new List<Clocks> { new() { Dt = value, Ts = value } }));
        Assert.Equal(1, await _connection.BulkInsertAsync("clocks", new List<Clocks> { new() { Dt = value, Ts = value } }));

        foreach (object?[] row in Raw("select dt, ts from clocks"))
        {
            Assert.Equal(value.Ticks, ((DateTime)row[0]!).Ticks);
            Assert.Equal(value.Ticks, ((DateTime)row[1]!).Ticks);
        }

        Assert.Equal(2, Count("clocks"));
    }

    [Theory]
    [InlineData("2026-07-01T12:30:15.123456Z")]
    [InlineData("2026-07-01T12:30:15.123456+05:00")]
    [InlineData("2026-07-01T12:30:15.123456-03:30")]
    [InlineData("2026-07-01T12:30:15.123456")]
    [InlineData("2026-07-01 12:30:15.123456")]
    public void CsvTextWithAZoneOrAnOffsetOrNoneGoesIntoADatetimeAsTheClockTheReaderGives(string text)
    {
        DateTime parsed = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        _connection.Execute(ClocksTable);
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes($"dt,ts\n{text},{text}\n"))).Open();
        Assert.Equal(1, _connection.BulkInsert("clocks", csv));

        object?[] row = Raw("select dt, ts from clocks")[0];
        Assert.Equal(parsed.Ticks, ((DateTime)row[0]!).Ticks);
        Assert.Equal(parsed.Ticks, ((DateTime)row[1]!).Ticks);
    }

    private sealed class Late
    {
        public long Big { get; set; }
    }

    /// <summary>
    /// The server answers late here: another connection holds the row that is
    /// to be written, for longer than the connection's own limit of one
    /// second. A limit of zero must wait for the answer however long it takes:
    /// it is neither a limit that has run out nor the connection's.
    /// </summary>
    [Fact]
    public async Task ACommandTimeoutOfZeroWaitsForAServerThatAnswersLate()
    {
        const string name = "isomerace_bulk_late";
        _connection.Execute($"drop table if exists {name}");
        _connection.Execute($"create table {name} (big bigint primary key)");
        try
        {
            using MySqlConnection connection = new(ConnectionString + ";Default Command Timeout=1");
            connection.Open();

            Task released = HoldRow();
            Assert.Equal(2, await connection.BulkInsertAsync(name, new[] { new Late { Big = 1 }, new Late { Big = 2 } }, commandTimeout: 0));
            await released;
            connection.Execute($"delete from {name}");

            released = HoldRow();
            Assert.Equal(2, connection.BulkInsert(name, new[] { new Late { Big = 1 }, new Late { Big = 2 } }, commandTimeout: 0));
            await released;

            Assert.Equal(2, Count(name));
        }
        finally
        {
            _connection.Execute($"drop table if exists {name}");
        }

        Task HoldRow()
        {
            DbTransaction holder = _source.BeginTransaction();
            _source.Execute($"insert into {name} values (1)", transaction: holder);

            return Task.Run(async () =>
            {
                await Task.Delay(1_600);
                holder.Dispose();
            });
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(null)]
    public async Task ACommandTimeoutOfZeroIsNoLimitAndOneOfThirtySecondsIsOne(int? seconds)
    {
        Assert.Equal(2, _connection.BulkInsert("bulk", Items(), commandTimeout: seconds));
        Assert.Equal(2, await _connection.BulkInsertAsync("bulk", Items(), commandTimeout: seconds));
        using CsvReader csv = Csv.From(CsvStream()).Open();
        Assert.Equal(2, _connection.BulkInsert("bulk", csv, commandTimeout: seconds));

        Assert.Equal(6, Count("bulk"));
    }

    // ===== Many rows in a statement =====

    /// <summary>What a counter of this session is at: the server counts every statement it runs.</summary>
    private int Counter(string name)
        => int.Parse((string)Raw($"show session status like '{name}'")[0][1]!, CultureInfo.InvariantCulture);

    [Fact]
    public void ManyRowsGoInOneStatementAndTheStatementsAreFewWhateverTheNumberOfRows()
    {
        _connection.Execute("create temporary table counted (v int not null)");
        int executed = Counter("Com_stmt_execute");
        int prepared = Counter("Com_stmt_prepare");

        Assert.Equal(10_000, _connection.BulkInsert("counted", Counting(10_000, null, 0)));

        // Nine statements of 1,024 rows, and the 784 rows left in one of 512, one of 256 and one of 16.
        Assert.Equal(12, Counter("Com_stmt_execute") - executed);
        Assert.Equal(4, Counter("Com_stmt_prepare") - prepared);
        Assert.Equal(10_000, Count("counted"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(1_023)]
    [InlineData(1_024)]
    [InlineData(1_025)]
    [InlineData(5_000)]
    public async Task AnyNumberOfRowsIsWrittenOnceEachInTheirOrder(int count)
    {
        _connection.Execute("create temporary table ordered (id int auto_increment primary key, v int not null)");

        Assert.Equal(count, _connection.BulkInsert("ordered", Counting(count, null, 0)));
        Assert.Equal(Enumerable.Range(1, count), _connection.Query<int>("select v from ordered order by id"));

        Assert.Equal(count, await _connection.BulkInsertAsync("ordered", Counting(count, null, 0)));
        Assert.Equal(2 * count, Count("ordered"));
    }

    private sealed class Wide
    {
        public int Id { get; set; }
        public string? Text { get; set; }
        public byte[]? Data { get; set; }
    }

    [Fact]
    public async Task RowsOfAnySizeAreWrittenWholeAndInTheirOrder()
    {
        _connection.Execute("create temporary table wide (id int primary key, text longtext, data longblob)");

        // Most rows small, some near the bound on a statement, some far past it, in turns.
        int[] sizes = [10, 0, 100_000, 5, 300_000, 255_000, 2_000_000, 20, 131_072, 131_072, 131_072, 40_000];
        List<Wide> rows =
        [
            .. Enumerable.Range(0, 300).Select(i => new Wide
            {
                Id = i,
                Text = new string((char)('a' + (i % 26)), i < 36 ? sizes[i % sizes.Length] : i),
                Data = i % 3 == 0 ? null : [.. Enumerable.Range(0, i < 36 ? sizes[(i + 5) % sizes.Length] / 8 : i).Select(b => (byte)(b + i))],
            }),
        ];

        Assert.Equal(300, _connection.BulkInsert("wide", rows));
        AssertWide();
        _connection.Execute("delete from wide");

        Assert.Equal(300, await _connection.BulkInsertAsync("wide", rows));
        AssertWide();

        void AssertWide()
        {
            List<Wide> back = _connection.Query<Wide>("select * from wide order by id");
            Assert.Equal(300, back.Count);

            for (int i = 0; i < back.Count; i++)
            {
                Assert.True(back[i].Id == i && back[i].Text == rows[i].Text, $"Row {i}");
                Assert.True(rows[i].Data == null ? back[i].Data == null : back[i].Data!.SequenceEqual(rows[i].Data!), $"Data of row {i}");
            }
        }
    }

    private sealed class Exact
    {
        public int Id { get; set; }
        public string? Text { get; set; }
        public byte[]? Data { get; set; }
        public double Ratio { get; set; }
        public decimal Amount { get; set; }
    }

    [Theory]
    [InlineData("")]
    [InlineData(",NO_BACKSLASH_ESCAPES")]
    [InlineData(",ANSI_QUOTES")]
    public void TextOfAnyCharactersAndNumbersOfAnySizeComeBackAsTheyWere(string mode)
    {
        _connection.Execute($"set session sql_mode = concat(@@session.sql_mode, '{mode}')");
        _connection.Execute("create temporary table exact (id int primary key, text text, data blob, ratio double, amount decimal(65, 28))");
        byte[] everyByte = [.. Enumerable.Range(0, 256).Select(b => (byte)b)];
        string everyCharacter = string.Concat(Enumerable.Range(0, 0x250).Select(c => (char)c));
        double[] ratios = [0.1 + 0.2, 1.0 / 3, double.MaxValue, double.MinValue, 2.2250738585072014E-308, -0.0, 123456789012345678];
        decimal[] amounts = [decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m, 1.10m, 0m, -1m, 7m];
        string[] texts = [everyCharacter, "'); drop table exact; -- ", "\\", "\\'", "\"", "@p1 ? :p2 `", ""];
        List<Exact> rows =
        [
            .. Enumerable.Range(0, ratios.Length).Select(i => new Exact
            {
                Id = i, Text = texts[i], Data = i % 2 == 0 ? everyByte : [], Ratio = ratios[i], Amount = amounts[i],
            }),
        ];

        Assert.Equal(rows.Count, _connection.BulkInsert("exact", rows));

        List<Exact> back = _connection.Query<Exact>("select * from exact order by id");
        Assert.Equal(rows.Select(row => row.Text), back.Select(row => row.Text));
        Assert.Equal(rows.Select(row => row.Ratio), back.Select(row => row.Ratio));
        Assert.Equal(rows.Select(row => row.Amount), back.Select(row => row.Amount));
        Assert.All(back, row => Assert.Equal(rows[row.Id].Data, row.Data));
    }

    [Fact]
    public void ATableOfManyColumnsIsWrittenWithFewerRowsInAStatement()
    {
        const int Columns = 300;
        const int Rows_ = 500;
        string names = string.Join(",", Enumerable.Range(0, Columns).Select(c => "c" + c));
        _connection.Execute($"create temporary table broad ({string.Join(", ", Enumerable.Range(0, Columns).Select(c => $"c{c} int"))})");
        StringBuilder text = new(names + "\n");

        for (int i = 0; i < Rows_; i++)
        {
            text.Append(string.Join(",", Enumerable.Range(0, Columns).Select(c => (i * Columns) + c))).Append('\n');
        }

        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes(text.ToString()))).Open();
        Assert.Equal(Rows_, _connection.BulkInsert("broad", csv));

        Assert.Equal(Rows_, Count($"broad where c299 = c0 + 299 and c150 = c0 + 150 and c0 % {Columns} = 0"));
        Assert.Equal(Rows_, Convert.ToInt32(Raw("select count(distinct c0) from broad")[0][0], CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AFailureAfterStatementsThatWereWrittenTakesTheirRowsBack()
    {
        _connection.Execute("create temporary table late (v int primary key)");
        _connection.Execute("insert into late values (3000)");

        // The server refuses the third statement.
        Assert.Equal(1062, Assert.Throws<MySqlException>(() => _connection.BulkInsert("late", Counting(5_000, null, 0))).Number);
        Assert.Equal(1, Count("late"));

        // The library refuses a value after two statements.
        string text = "v\n" + string.Join("\n", Enumerable.Range(4_000, 2_500)) + "\nabc\n";
        await using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes(text))).Open();
        DataException error = await Assert.ThrowsAsync<DataException>(() => _connection.BulkInsertAsync("late", csv));
        Assert.Contains("Line 2502", error.Message);
        Assert.Equal(1, Count("late"));

        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into late values (10000)", transaction: transaction);
        Assert.Throws<MySqlException>(() => _connection.BulkInsert("late", Counting(5_000, null, 0), transaction));
        Assert.Equal(2, Count("late", transaction));
        transaction.Commit();
        Assert.Equal([3000, 10000], Raw("select v from late order by v").Select(row => row[0]));
    }

    [Fact]
    public void AValueOutsideAnUnsignedColumnIsADataExceptionNamingTheColumn()
    {
        _connection.Execute("create temporary table narrow (v tinyint unsigned)");

        DataException error = Assert.Throws<DataException>(
            () => _connection.BulkInsert("narrow", new List<OneInt> { new() { V = 200 }, new() { V = -1 } }));

        Assert.Contains("'v'", error.Message);
        Assert.Equal(0, Count("narrow"));
    }

    [Fact]
    public void AGuidGoesIntoABinaryColumnAsItsBytesAndABoolIntoABit()
    {
        _connection.Execute("create temporary table packed (reference binary(16), flag bit(1))");

        Assert.Equal(2, _connection.BulkInsert("packed", new[]
        {
            new { Reference = FirstReference, Flag = true },
            new { Reference = SecondReference, Flag = false },
        }));

        Assert.Equal([(FirstReference, true), (SecondReference, false)],
            _connection.Query<(Guid, bool)>("select reference, flag from packed order by flag desc"));
    }

    [Fact]
    public void AGuidGoesIntoABinaryColumnInTheOrderTheConnectionSays()
    {
        // The provider's setting for GUIDs as the server's uuid_to_bin writes them.
        using MySqlConnection connection = new(ConnectionString + ";Guid Format=Binary16");
        connection.Open();
        connection.Execute("create temporary table ordered (reference binary(16))");

        Assert.Equal(1, connection.BulkInsert("ordered", new[] { new { Reference = FirstReference } }));
        connection.Execute("insert into ordered values (@reference)", new { reference = SecondReference });

        Assert.Equal([SecondReference, FirstReference], connection.Query<Guid>("select reference from ordered order by reference"));
        Assert.Equal(FirstReference.ToString(), connection.ExecuteScalar<string>(
            "select max(bin_to_uuid(reference)) from ordered"));
    }

    // ===== Views, numbers in a tinyint(1), transactions that end or begin outside the call =====

    /// <summary>A table that other connections see, dropped when disposed: a view, a second connection and a distributed transaction need one.</summary>
    private sealed class RealTable : IDisposable
    {
        private readonly MySqlConnection _connection;

        public RealTable(MySqlConnection connection, string columns)
        {
            _connection = connection;
            _connection.Execute($"create table {Name} ({columns})");
        }

        public string Name { get; } = "isomerace_" + Guid.NewGuid().ToString("N");

        public void Dispose() => _connection.Execute($"drop table {Name}");
    }

    [Fact]
    public async Task ThroughAViewAnAutoIncrementColumnIsLeftToTheDatabaseAndAGeneratedOneIsNotKnownToBeGenerated()
    {
        using RealTable table = new(_connection, "id int auto_increment primary key, a int, b int as (a * 2) stored");
        string view = table.Name + "_view";
        _connection.Execute($"create view {view} as select id, a, b from {table.Name}");

        try
        {
            Assert.Equal(1, _connection.BulkInsert(view, new[] { new { Id = 77, A = 5 } }));
            Assert.Equal(1, await _connection.BulkInsertAsync(view, new[] { new { Id = 77, A = 6 } }));
            Assert.Equal(1, _connection.BulkInsert(view, new[] { new { Id = 77, A = 7 } }, keepIdentity: true));

            // The server describes a view's column by its type only, so the value is written, and refused.
            Assert.Equal(3105, Assert.Throws<MySqlException>(() => _connection.BulkInsert(view, new[] { new { A = 8, B = 9 } })).Number);

            Assert.Equal(["1,5,10", "2,6,12", "77,7,14"], Raw($"select id, a, b from {table.Name} order by id").Select(row => string.Join(",", row)));
        }
        finally
        {
            _connection.Execute($"drop view {view}");
        }
    }

    private enum Level
    {
        None,
        High = 7,
    }

    [Fact]
    public async Task ANumberGoesIntoATinyintOfOneAsTheNumberItIs()
    {
        _connection.Execute("create temporary table tiny (id int auto_increment primary key, v tinyint(1), b bool)");
        using WrappedConnection wrapper = new(_connection);

        _connection.BulkInsert("tiny", new[] { new { V = 5, B = true }, new { V = -3, B = false }, new { V = 0, B = true }, new { V = 1, B = false } });
        await _connection.BulkInsertAsync("tiny", new[] { new { V = (long?)127, B = 2 }, new { V = (long?)null, B = 0 } });
        _connection.BulkInsert("tiny", new[] { new { V = Level.High, B = (Level?)Level.None } });
        wrapper.BulkInsert("tiny", new[] { new { V = 9m, B = (byte)3 } });

        // Of a value whose column says nothing of its type, the value itself decides.
        using DataTable table = new();
        table.Columns.Add("v", typeof(object));
        table.Rows.Add(6);
        table.Rows.Add(Level.High);
        table.Rows.Add(true);
        table.Rows.Add("true");
        table.Rows.Add(DBNull.Value);
        _connection.BulkInsert("tiny", table.CreateDataReader());

        Assert.Equal(
            ["5,1", "-3,0", "0,1", "1,0", "127,2", ",0", "7,0", "9,3", "6,", "7,", "1,", "1,", ","],
            Raw("select cast(v as char), cast(b as char) from tiny order by id").Select(row => $"{row[0]},{row[1]}"));

        // As a parameter of one insert writes it.
        _connection.Execute("insert into tiny (v) values (@v)", new { v = 5 });
        Assert.Equal(2, Count("tiny where v = 5"));
    }

    [Fact]
    public void ANumberThatATinyintOfOneCannotHoldIsADataExceptionAndSoIsOneInACsvFile()
    {
        _connection.Execute("create temporary table tiny (v tinyint(1))");

        DataException error = Assert.Throws<DataException>(() => _connection.BulkInsert("tiny", new[] { new { V = 5 }, new { V = 128 } }));
        Assert.Contains("'v'", error.Message);

        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("v\ntrue\n5\n"))).Open();
        Assert.Contains("Line 3", Assert.Throws<DataException>(() => _connection.BulkInsert("tiny", csv)).Message);

        Assert.Equal(0, Count("tiny"));
    }

    [Fact]
    public async Task ADeadlockEndsTheGivenTransaction()
    {
        using RealTable table = new(_connection, "v int primary key");
        using DbTransaction transaction = _connection.BeginTransaction();
        using DbTransaction other = _source.BeginTransaction();
        _connection.Execute($"insert into {table.Name} values (500)", transaction: transaction);

        // The server gives up the transaction that has changed the fewest rows.
        _source.BulkInsert(table.Name, Counting(400, null, 0), other);
        Task<int> waiting = Task.Run(() => _source.Execute($"insert into {table.Name} values (500)", transaction: other));
        await Task.Delay(300);

        Assert.Equal(1213, Assert.Throws<MySqlException>(() => _connection.BulkInsert(table.Name, new[] { new OneInt { V = 7 } }, transaction)).Number);
        Assert.Equal(1, await waiting);

        // The earlier work is gone, and what follows is in no transaction.
        other.Rollback();
        Assert.Equal(0, Count(table.Name, transaction));
        _connection.Execute($"insert into {table.Name} values (501)", transaction: transaction);
        transaction.Rollback();
        Assert.Equal(501, Raw($"select v from {table.Name}")[0][0]);
    }

    [Fact]
    public async Task ATransactionThatWasBegunWithAStatementIsCommittedUnlessTheRowsAreGivenATransaction()
    {
        _connection.Execute("create temporary table begun (v int)");
        _connection.Execute("start transaction");
        _connection.Execute("insert into begun values (1)");

        Assert.Equal(1, await _connection.BulkInsertAsync("begun", new[] { new OneInt { V = 2 } }));

        _connection.Execute("rollback");
        Assert.Equal([1, 2], Raw("select v from begun order by v").Select(row => row[0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InsideATransactionScopeTheRowsAreTheScopes(bool wrapped)
    {
        using RealTable table = new(_connection, "v int primary key");

        using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        {
            using DbConnection inside = Opened();
            Assert.Equal(1, inside.BulkInsert(table.Name, new[] { new OneInt { V = 1 } }));
        }

        Assert.Equal(0, Count(table.Name));

        using (TransactionScope scope = new(TransactionScopeAsyncFlowOption.Enabled))
        {
            using DbConnection inside = Opened();
            inside.Execute($"insert into {table.Name} values (3000)");
            Assert.Equal(2, inside.BulkInsert(table.Name, Counting(2, null, 0)));
            Assert.Equal(1, await inside.BulkInsertAsync(table.Name, new[] { new OneInt { V = 3 } }));

            // A failed one takes back its own rows, those of the statements before the failure too.
            Assert.Throws<MySqlException>(() => inside.BulkInsert(table.Name, Counting(5_000, null, 0).Skip(3)));
            await Assert.ThrowsAsync<MySqlException>(() => inside.BulkInsertAsync(table.Name, Counting(5_000, null, 0).Skip(3)));
            Assert.Equal(4, inside.ExecuteScalar<int>($"select count(*) from {table.Name}"));
            scope.Complete();
        }

        Assert.Equal([1, 2, 3, 3000], Raw($"select v from {table.Name} order by v").Select(row => row[0]));

        DbConnection Opened()
        {
            MySqlConnection connection = new(ConnectionString);
            connection.Open();
            return wrapped ? new WrappedConnection(connection) : connection;
        }
    }

    [Fact]
    public void AClosedConnectionInATransactionScopeAndOneEnlistedByHandAreInThatTransaction()
    {
        using RealTable table = new(_connection, "v int primary key");

        using (TransactionScope scope = new())
        {
            using MySqlConnection closed = new(ConnectionString);
            Assert.Equal(2, closed.BulkInsert(table.Name, Counting(2, null, 0)));
            Assert.Equal(ConnectionState.Closed, closed.State);
            scope.Complete();
        }

        Assert.Equal(2, Count(table.Name));

        using CommittableTransaction given = new();
        using MySqlConnection enlisted = new(ConnectionString);
        enlisted.Open();
        enlisted.EnlistTransaction(given);
        Assert.Equal(1, enlisted.BulkInsert(table.Name, new[] { new OneInt { V = 3 } }));
        given.Rollback();

        Assert.Equal(2, Count(table.Name));
    }

    [Fact]
    public void AtMostElevenStatementsAreKeptPreparedForATable()
    {
        _connection.Execute("create temporary table prepared (v int not null)");
        int before = Counter("Com_stmt_prepare");

        // Every number of rows there can be in a statement: 1,024, 512, and so on to 1.
        Assert.Equal(2_047, _connection.BulkInsert("prepared", Counting(2_047, null, 0)));
        Assert.Equal(11, Counter("Com_stmt_prepare") - before);

        // The provider has them all still.
        Assert.Equal(2_047, _connection.BulkInsert("prepared", Counting(2_047, null, 0)));
        Assert.Equal(11, Counter("Com_stmt_prepare") - before);
    }

    [Theory]
    [InlineData("Utc", DateTimeKind.Local)]
    [InlineData("Local", DateTimeKind.Utc)]
    [InlineData("Unspecified", null)]
    public void ADateTimeOffsetIsWrittenAsUtcWhateverKindTheConnectionSaysAndADateTimeAsTheProviderAllows(string setting, DateTimeKind? refused)
    {
        using MySqlConnection connection = new(ConnectionString + ";DateTimeKind=" + setting);
        connection.Open();
        connection.Execute("create temporary table kinds (moment datetime(6), stamped timestamp(6) null)");
        DateTimeOffset moment = new(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(5));
        Moments row = new() { Moment = moment, Stamped = moment };

        Assert.Equal(1, connection.BulkInsert("kinds", new[] { row }));
        using WrappedConnection wrapper = new(connection);
        Assert.Equal(1, wrapper.BulkInsert("kinds", new[] { row }));
        connection.Execute("insert into kinds values (@Moment, @Stamped)", row);

        Assert.Equal(3, connection.ExecuteScalar<int>("select count(*) from kinds where moment = '2026-07-01 07:00:00' and stamped = moment"));
        Assert.All(connection.Query<Moments>("select * from kinds"), back => Assert.Equal((moment, moment), (back.Moment, back.Stamped)));
        Assert.Equal(moment, connection.ExecuteScalar<DateTimeOffset>("select moment from kinds limit 1"));

        // The setting is there to refuse a time of the wrong kind: a bulk insert does not get round it.
        foreach (DateTimeKind kind in new[] { DateTimeKind.Utc, DateTimeKind.Local, DateTimeKind.Unspecified })
        {
            var clock = new[] { new { Moment = new DateTime(2026, 7, 1, 12, 0, 0, kind) } };

            if (kind == refused)
            {
                Assert.ThrowsAny<Exception>(() => connection.BulkInsert("kinds", clock));
            }
            else
            {
                Assert.Equal(1, connection.BulkInsert("kinds", clock));
            }
        }
    }
}
