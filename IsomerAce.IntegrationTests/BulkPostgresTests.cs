using IsomerAce.Data;
using Microsoft.Data.SqlClient;
using Npgsql;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace IsomerAce.IntegrationTests;

/// <summary>
/// Bulk insert on PostgreSQL: objects, a reader and CSV into a temporary table.
/// Needs a server: the connection string comes from the environment variable
/// ISOMERACE_POSTGRES, and defaults as in <see cref="PostgresTests"/>.
/// </summary>
public sealed class BulkPostgresTests : IDisposable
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
        Environment.GetEnvironmentVariable("ISOMERACE_POSTGRES")
        ?? "Host=localhost;Database=isomerace;Username=isomerace;Password=isomerace";

    private static readonly Guid FirstReference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");
    private static readonly Guid SecondReference = Guid.Parse("0a3c9c1e-5f27-4d1e-8c55-1d7e5b8f2a40");
    private static readonly DateTime FirstMoment = new(2011, 9, 8, 13, 1, 56);
    private static readonly DateTime SecondMoment = new(2026, 12, 15, 0, 0, 0);

    private readonly NpgsqlConnection _connection = new(ConnectionString);

    /// <summary>A second connection holds the rows to copy: a reader keeps its connection busy.</summary>
    private readonly NpgsqlConnection _source = new(ConnectionString);

    public BulkPostgresTests()
    {
        _connection.Open();
        _connection.Execute("""
            create temp table bulk (
                id serial primary key, big bigint, amount numeric(18, 4), flag boolean, moment timestamp,
                reference uuid, name text, note text, maybe integer);
            """);
        _source.Open();
        _source.Execute("""
            create temp table bulk_source (
                id serial primary key, big bigint, amount numeric(18, 4), flag boolean, moment timestamp,
                reference uuid, name text, note text, maybe integer);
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
        create temp table types (
            id serial primary key,
            small smallint, int4 integer, big bigint, flag boolean, amount numeric(18, 4), rl real, dbl double precision,
            day date, clock time, stamp timestamp, stamptz timestamptz, ref uuid, txt text, vc varchar(50), ch char(5),
            blob bytea, doc jsonb,
            twice integer generated always as (int4 * 2) stored,
            fallback integer not null default 77)
        """;

    private class Typed
    {
        public short Small { get; set; }
        public int Int4 { get; set; }
        public long Big { get; set; }
        public bool Flag { get; set; }
        public decimal Amount { get; set; }
        public float Rl { get; set; }
        public double Dbl { get; set; }
        public DateTime Day { get; set; }
        public TimeSpan Clock { get; set; }
        public DateTime Stamp { get; set; }
        public DateTime Stamptz { get; set; }
        public Guid Ref { get; set; }
        public string? Txt { get; set; }
        public string? Vc { get; set; }
        public string? Ch { get; set; }
        public byte[]? Blob { get; set; }
        public string? Doc { get; set; }
    }

    private sealed class TypedBack : Typed
    {
        public int Twice { get; set; }
        public int Fallback { get; set; }
    }

    private static Typed TypedRow() => new()
    {
        Small = -30000,
        Int4 = 123456,
        Big = 9_000_000_000,
        Flag = true,
        Amount = 149.9012m,
        Rl = 1.5f,
        Dbl = Math.PI,
        Day = new DateTime(2026, 1, 2),
        Clock = new TimeSpan(0, 13, 14, 15).Add(TimeSpan.FromTicks(1234560)),
        Stamp = new DateTime(2026, 1, 2, 3, 4, 5).AddTicks(1234560),
        Stamptz = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234560),
        Ref = TypedGuid,
        Txt = LongText,
        Vc = "日本語 \U0001F600",
        Ch = "abc",
        Blob = [0, 1, 2, 255],
        Doc = "{\"a\": 1, \"b\": [1, 2]}",
    };

    private static void AssertTyped(TypedBack row, bool withBlob)
    {
        Typed expected = TypedRow();
        Assert.Equal(expected.Small, row.Small);
        Assert.Equal(expected.Int4, row.Int4);
        Assert.Equal(expected.Big, row.Big);
        Assert.True(row.Flag);
        Assert.Equal(expected.Amount, row.Amount);
        Assert.Equal(expected.Rl, row.Rl);
        Assert.Equal(expected.Dbl, row.Dbl);
        Assert.Equal(expected.Day, row.Day);
        Assert.Equal(expected.Clock, row.Clock);
        Assert.Equal(expected.Stamp, row.Stamp);
        Assert.Equal(expected.Stamptz.Ticks, row.Stamptz.Ticks);
        Assert.Equal(expected.Ref, row.Ref);
        Assert.Equal(expected.Txt, row.Txt);
        Assert.Equal(expected.Vc, row.Vc);
        Assert.Equal("abc  ", row.Ch);

        if (withBlob)
        {
            Assert.Equal(expected.Blob, row.Blob);
        }

        // The generated column and the column with a default are the database's.
        Assert.Equal(row.Int4 * 2, row.Twice);
        Assert.Equal(77, row.Fallback);
    }

    [Fact]
    public void ObjectsOfEveryColumnTypeAreWrittenAndReadBackValueByValue()
    {
        _connection.Execute(TypesTable);

        Assert.Equal(1, _connection.BulkInsert("types", new[] { TypedRow() }));

        TypedBack back = Assert.Single(_connection.Query<TypedBack>("select * from types"));
        AssertTyped(back, withBlob: true);
        Assert.Equal(1, Convert.ToInt32(Raw("select doc->>'a' from types")[0][0], CultureInfo.InvariantCulture));
        Assert.Equal(1, Count("types"));
    }

    [Fact]
    public void CsvTextOfEveryColumnTypeIsWrittenAndReadBackValueByValue()
    {
        _connection.Execute(TypesTable);
        string text = "Small,Int4,Big,Flag,Amount,Rl,Dbl,Day,Clock,Stamp,Stamptz,Ref,Txt,Vc,Ch,Doc\n"
            + $"-30000,123456,9000000000,true,149.9012,1.5,{Math.PI.ToString("R", CultureInfo.InvariantCulture)},2026-01-02,13:14:15.123456,"
            + "2026-01-02T03:04:05.123456,2026-01-02T03:04:05.123456Z,"
            + $"{TypedGuid},\"{LongText}\",日本語 \U0001F600,abc,\"{{\"\"a\"\": 1, \"\"b\"\": [1, 2]}}\"\n";
        using CsvReader csv = Csv.From(new MemoryStream(new UTF8Encoding(false).GetBytes(text))).Open();

        Assert.Equal(1, _connection.BulkInsert("types", csv));

        AssertTyped(Assert.Single(_connection.Query<TypedBack>("select * from types")), withBlob: false);
        Assert.Equal(1, Convert.ToInt32(Raw("select doc->>'a' from types")[0][0], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ALocalOrOffsetTimeGoesIntoATimestamptzAsTheSameMoment()
    {
        _connection.Execute("create temp table moments (stamptz timestamptz, offsetted timestamptz)");
        DateTime local = new(2026, 7, 1, 12, 0, 0, DateTimeKind.Local);

        _connection.BulkInsert("moments", new[] { new { Stamptz = local, Offsetted = new DateTime(2026, 7, 1, 7, 0, 0, DateTimeKind.Utc) } });

        object?[] row = Raw("select stamptz, offsetted from moments")[0];
        Assert.Equal(local.ToUniversalTime(), ((DateTime)row[0]!).ToUniversalTime());
        Assert.Equal(new DateTime(2026, 7, 1, 7, 0, 0, DateTimeKind.Utc), ((DateTime)row[1]!).ToUniversalTime());
        _connection.Execute("delete from moments");

        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes(
            "stamptz,offsetted\n2026-07-01T12:00:00Z,2026-07-01T12:00:00+05:00\n2026-07-01T12:00:00.5-03:00,2026-07-01T12:00:00Z\n"))).Open();
        Assert.Equal(2, _connection.BulkInsert("moments", csv));
        List<object?[]> rows = Raw("select stamptz, offsetted from moments order by stamptz, offsetted");
        Assert.Contains(rows, r => ((DateTime)r[0]!).ToUniversalTime() == new DateTime(2026, 7, 1, 15, 0, 0, 500, DateTimeKind.Utc));
        Assert.Contains(rows, r => ((DateTime)r[0]!).ToUniversalTime() == new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void ADateTimeOffsetMemberGoesIntoATimestamptzAsTheSameMomentOrIsRefusedAsInvalidOperation()
    {
        _connection.Execute("create temp table moments (stamptz timestamptz)");
        DateTimeOffset moment = new(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(5));

        try
        {
            _connection.BulkInsert("moments", new[] { new { Stamptz = moment } });
        }
        catch (InvalidOperationException)
        {
            // Naming the columns, as the specification says of a value with no conversion: acceptable.
            return;
        }

        Assert.Equal(moment.UtcDateTime, ((DateTime)Raw("select stamptz from moments")[0][0]!).ToUniversalTime());
    }

    [Fact]
    public void ACsvTimeWithoutAZoneIntoATimestamptzIsTakenAsUtc()
    {
        _connection.Execute("create temp table moments (stamptz timestamptz)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("stamptz\n2026-07-01T12:00:00Z\n2026-07-01T12:00:00\n"))).Open();

        Assert.Equal(2, _connection.BulkInsert("moments", csv));

        Assert.Equal(2, Count("moments"));
        Assert.Equal(2, _connection.ExecuteScalar<long>("select count(*) from moments where stamptz = timestamptz '2026-07-01 12:00:00+00'"));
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
        public int? Int4 { get; set; }
        public bool? Flag { get; set; }
        public decimal? Amount { get; set; }
        public DateTime? Stamp { get; set; }
        public Guid? Ref { get; set; }
        public string? Txt { get; set; }
        public byte[]? Blob { get; set; }
        public TimeSpan? Clock { get; set; }
        public string? Doc { get; set; }
    }

    [Fact]
    public void NullsAreWrittenToEveryKindOfColumn()
    {
        _connection.Execute(TypesTable);

        _connection.BulkInsert("types", new List<NullableTyped> { new(), new() { Int4 = 5, Ref = TypedGuid } });

        object?[] empty = Raw("select small, int4, flag, amount, stamp, ref, txt, blob, clock, doc, twice from types order by id")[0];
        Assert.All(empty, value => Assert.Null(value));
        Assert.Equal(10, Convert.ToInt32(Raw("select twice from types order by id")[1][0], CultureInfo.InvariantCulture));
    }

    [Fact]
    public void SerialAndGeneratedByDefaultIdentityColumnsAreLeftToTheDatabaseUnlessKeepIdentityIsTrue()
    {
        _connection.Execute("create temp table by_default (id integer generated by default as identity primary key, name text)");
        List<IdName> rows = [new() { Id = 100, Name = "a" }, new() { Id = 200, Name = "b" }];

        Assert.Equal(2, _connection.BulkInsert("by_default", rows));
        Assert.Equal([1, 2], Raw("select id from by_default order by id").Select(row => row[0]));

        _connection.Execute("delete from by_default");
        Assert.Equal(2, _connection.BulkInsert("by_default", rows, keepIdentity: true));
        Assert.Equal([100, 200], Raw("select id from by_default order by id").Select(row => row[0]));

        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("id,name\n7,c\n"))).Open();
        _connection.Execute("create temp table serials (id serial primary key, name text)");
        Assert.Equal(1, _connection.BulkInsert("serials", csv));
        Assert.Equal([1], Raw("select id from serials").Select(row => row[0]));
    }

    [Fact]
    public void GeneratedAlwaysAsIdentityIsLeftOutAndWithKeepIdentityCopyWritesTheGivenValues()
    {
        _connection.Execute("create temp table always_id (id integer generated always as identity primary key, name text)");
        List<IdName> rows = [new() { Id = 100, Name = "a" }, new() { Id = 200, Name = "b" }];

        Assert.Equal(2, _connection.BulkInsert("always_id", rows));
        Assert.Equal([1, 2], Raw("select id from always_id order by id").Select(row => row[0]));

        // An insert would be refused ("cannot insert a non-DEFAULT value"); COPY is not: PostgreSQL takes the given values.
        Assert.Equal(2, _connection.BulkInsert("always_id", rows, keepIdentity: true));
        Assert.Equal([1, 2, 100, 200], Raw("select id from always_id order by id").Select(row => row[0]));
    }

    [Fact]
    public void AGeneratedStoredColumnIsNeverWrittenWhateverTheSource()
    {
        _connection.Execute("create temp table gen (a integer, b integer generated always as (a * 2) stored)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("a,b\n21,999\n"))).Open();

        Assert.Equal(1, _connection.BulkInsert("gen", csv));

        Assert.Equal(42, Raw("select b from gen")[0][0]);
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
    public void AValueTooLongForItsColumnWritesNothingAndTheErrorIsThatOfPostgreSql()
    {
        _connection.Execute(TypesTable);

        PostgresException varchar = Assert.Throws<PostgresException>(() => _connection.BulkInsert("types",
            new List<Short> { new() { Vc = "fits" }, new() { Vc = "fits too" }, new() { Vc = new string('x', 51) }, new() { Vc = "never" } }));
        Assert.Equal("22001", varchar.SqlState);
        Assert.Equal(0, Count("types"));

        PostgresException character = Assert.Throws<PostgresException>(() => _connection.BulkInsert("types",
            new List<Short> { new() { Ch = "fits" }, new() { Ch = "toolong" } }));
        Assert.Equal("22001", character.SqlState);
        Assert.Equal(0, Count("types"));
    }

    private const string StrictTable = "create temp table strict (id integer primary key, name varchar(10) not null, big bigint check (big >= 0))";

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
        Assert.Equal("23505", Assert.Throws<PostgresException>(() => _connection.BulkInsert("strict", duplicate)).SqlState);
        Assert.Equal(0, Count("strict"));

        List<Strict> negative = StrictRows();
        negative[2].Big = -1;
        Assert.Equal("23514", Assert.Throws<PostgresException>(() => _connection.BulkInsert("strict", negative)).SqlState);
        Assert.Equal(0, Count("strict"));

        List<Strict> unnamed = StrictRows();
        unnamed[2].Name = null;
        Assert.Equal("23502", Assert.Throws<PostgresException>(() => _connection.BulkInsert("strict", unnamed)).SqlState);
        Assert.Equal(0, Count("strict"));
    }

    [Fact]
    public void AFailureInAGivenTransactionLeavesTheTransactionAsItWasAndUsable()
    {
        _connection.Execute(StrictTable);
        List<Strict> rows = StrictRows();
        rows[2].Id = 1;

        using DbTransaction transaction = _connection.BeginTransaction();
        _connection.Execute("insert into strict values (100, 'early', 1)", transaction: transaction);

        Assert.Throws<PostgresException>(() => _connection.BulkInsert("strict", rows, transaction));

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

        await Assert.ThrowsAsync<PostgresException>(() => _connection.BulkInsertAsync("strict", rows));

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
        _connection.Execute("create temp table plain_names (v integer)");
        foreach (string name in new[] { "plain_names", "pg_temp.plain_names", "\"plain_names\"", "pg_temp.\"plain_names\"", "PLAIN_NAMES" })
        {
            Assert.Equal(2, _connection.BulkInsert(name, new List<OneInt> { new() { V = 1 }, new() { V = 2 } }));
        }

        Assert.Equal(10, Count("plain_names"));

        _connection.Execute("create temp table \"Odd Table\" (\"First Name\" text, \"say \"\"hi\"\"\" integer, \"a]b\" integer, id serial)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("First Name,\"say \"\"hi\"\"\",a]b\nAnn,3,4\n"))).Open();
        Assert.Equal(1, _connection.BulkInsert("\"Odd Table\"", csv));
        Assert.Equal(["Ann", 3, 4], Raw("select \"First Name\", \"say \"\"hi\"\"\", \"a]b\" from \"Odd Table\"")[0]);
        Assert.Equal(1, Raw("select id from \"Odd Table\"")[0][0]);

        Assert.Equal(1, _connection.BulkInsert("pg_temp.\"Odd Table\"", new List<OddRow> { new() { First = "Bob" } }));
    }

    [Fact]
    public void AHostileCsvHeaderIsRefusedAndNothingIsDropped()
    {
        _connection.Execute("create temp table target (id integer, v text)");
        _connection.Execute("insert into target values (1, 'kept')");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("id,\"x\"\"); drop table target; --\"\n2,3\n"))).Open();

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

        object?[] sums = Raw("select count(*), sum(big), sum(amount), count(*) filter (where flag), count(maybe), sum(maybe) from bulk")[0];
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
        _connection.Execute($"create table {name} (v integer not null)");
        try
        {
            await using NpgsqlConnection closed = new(ConnectionString);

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
        _connection.Execute($"create table {name} (v integer not null)");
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
    public async Task ASourceReaderFromSqlServerIsWrittenToPostgreSql()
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
    public async Task ASourceReaderFromPostgreSqlIsWrittenToSqlServer()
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
        _connection.Execute("create temp table cancelled (v integer not null)");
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
        _connection.Execute("create temp table refused (v integer not null)");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => _connection.BulkInsert("refused", new List<WithMoment> { new() { V = DateTime.Now } }));

        Assert.Contains("'V' (DateTime)", error.Message);
        Assert.Contains("'v' (Int32)", error.Message);
        Assert.Equal(0, Count("refused"));
    }

    [Fact]
    public void AValueThatFailsToConvertInACsvFileIsADataExceptionNamingBothColumnsAndTheLine()
    {
        _connection.Execute("create temp table converted (v integer not null)");
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes("V\n1\n2\nabc\n"))).Open();

        DataException error = Assert.Throws<DataException>(() => _connection.BulkInsert("converted", csv));

        Assert.Contains("'V'", error.Message);
        Assert.Contains("'v'", error.Message);
        Assert.Contains("Line 4", error.Message);
        Assert.Equal(0, Count("converted"));
    }

    [Fact]
    public async Task AConnectionClassThatWrapsAnNpgsqlConnectionWritesObjectsAndCsvInEveryForm()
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
    public void ASerialColumnBehindAWrapperIsNotKnownToBeGeneratedSoGivenValuesAreWrittenAndOtherRowsGetTheSequence()
    {
        using WrappedConnection wrapper = new(_connection);

        // PostgreSQL's own schema result does not say which columns are serial; the library asks the catalog
        // only when the connection's class is the provider's. Behind a wrapper a given id is written, keepIdentity or not.
        Assert.Equal(2, wrapper.BulkInsert("bulk", new List<ItemWithId> { new() { Id = 100, Big = 1, Name = "a" }, new() { Id = 200, Big = 2, Name = "b" } }));
        Assert.Equal([100, 200], Rows().Select(row => row.Id));
        _connection.Execute("delete from bulk");

        // Without an id in the source the sequence numbers the rows, as it does for the provider's own class.
        Assert.Equal(2, wrapper.BulkInsert("bulk", Items()));
        Assert.Equal([1, 2], Rows().Select(row => row.Id));
    }

    [Fact]
    public void AWrappedConnectionTakesTheSavepointOfThePostgreSqlTransaction()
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
        public DateTime Ts { get; set; }
        public DateTime Tstz { get; set; }
    }

    private const string ClocksTable = "create temp table clocks (ts timestamp, tstz timestamptz)";

    private static DateTime Moment(DateTimeKind kind) => new DateTime(2026, 7, 1, 12, 30, 15, kind).AddTicks(1234560);

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public async Task AnyKindOfDateTimeIntoATimestampKeepsItsClockAndIntoATimestamptzIsTheSameMomentUtcAsIsLocalConvertedUnspecifiedTakenAsUtc(DateTimeKind kind)
    {
        DateTime value = Moment(kind);
        DateTime moment = kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

        _connection.Execute(ClocksTable);
        Assert.Equal(1, _connection.BulkInsert("clocks", new List<Clocks> { new() { Ts = value, Tstz = value } }));
        Assert.Equal(1, await _connection.BulkInsertAsync("clocks", new List<Clocks> { new() { Ts = value, Tstz = value } }));

        foreach (object?[] row in Raw("select ts, tstz from clocks"))
        {
            // The clock as it was given, whatever the kind; the moment as above.
            Assert.Equal(value.Ticks, ((DateTime)row[0]!).Ticks);
            Assert.Equal(moment.Ticks, ((DateTime)row[1]!).ToUniversalTime().Ticks);
        }

        Assert.Equal(2, Count("clocks"));
    }

    [Theory]
    [InlineData("2026-07-01T12:30:15.123456Z")]
    [InlineData("2026-07-01T12:30:15.123456+05:00")]
    [InlineData("2026-07-01T12:30:15.123456-03:30")]
    [InlineData("2026-07-01T12:30:15.123456")]
    [InlineData("2026-07-01 12:30:15.123456")]
    public void CsvTextWithAZoneOrAnOffsetOrNoneGoesIntoATimestampAsItsClockAndIntoATimestamptzAsTheMoment(string text)
    {
        // What the reader makes of the text is what the database gets: Z is UTC, an offset a moment, no zone UTC for a timestamptz.
        DateTime parsed = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        DateTime moment = parsed.Kind switch
        {
            DateTimeKind.Unspecified => DateTime.SpecifyKind(parsed, DateTimeKind.Utc),
            _ => parsed.ToUniversalTime(),
        };

        _connection.Execute(ClocksTable);
        using CsvReader csv = Csv.From(new MemoryStream(Encoding.UTF8.GetBytes($"ts,tstz\n{text},{text}\n"))).Open();
        Assert.Equal(1, _connection.BulkInsert("clocks", csv));

        object?[] row = Raw("select ts, tstz from clocks")[0];
        Assert.Equal(parsed.Ticks, ((DateTime)row[0]!).Ticks);
        Assert.Equal(moment.Ticks, ((DateTime)row[1]!).ToUniversalTime().Ticks);
    }

    [Fact]
    public void ADateTimeOffsetMemberGoesIntoATimestamptzAsTheSameMoment()
    {
        _connection.Execute("create temp table offsets (moment timestamptz)");
        DateTimeOffset moment = new(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(5));

        Assert.Equal(1, _connection.BulkInsert("offsets", new[] { new { Moment = moment } }));

        Assert.Equal(moment.UtcDateTime, ((DateTime)Raw("select moment from offsets")[0][0]!).ToUniversalTime());
    }

    private sealed class Late
    {
        public long Big { get; set; }
    }

    /// <summary>
    /// The server answers late here, after the rows are in: each row waits in
    /// a check constraint, longer together than the connection's own limit of
    /// one second. A limit of zero must wait for the answer however long it
    /// takes: it is neither a limit that has run out nor the connection's.
    /// </summary>
    [Fact]
    public async Task ACommandTimeoutOfZeroWaitsForAServerThatAnswersLate()
    {
        using NpgsqlConnection connection = new(ConnectionString + ";Command Timeout=1");
        connection.Open();
        connection.Execute("create temp table bulk_late (big bigint check (pg_sleep(0.8)::text is not null))");
        Late[] rows = [new Late { Big = 1 }, new Late { Big = 2 }];

        Assert.Equal(2, await connection.BulkInsertAsync("bulk_late", rows, commandTimeout: 0));
        Assert.Equal(2, connection.BulkInsert("bulk_late", rows, commandTimeout: 0));

        Assert.Equal(4L, connection.ExecuteScalar<long>("select count(*) from bulk_late", commandTimeout: 0));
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
}
