using IsomerAce.Data;
using MySqlConnector;
using System.Data;

namespace IsomerAce.IntegrationTests;

/// <summary>
/// The library on MySQL. Needs a server: the connection string comes from
/// the environment variable ISOMERACE_MYSQL, and defaults to a local
/// database, user and password all named isomerace. Every table it creates
/// is temporary, and every procedure is dropped again. MySQL has no array
/// columns: a collection is expanded for <c>in</c>. It has no type for a
/// moment with an offset or for a GUID either: they are a <c>datetime</c> in
/// UTC and a <c>char(36)</c>, which is what the provider takes them for.
/// </summary>
public sealed class MySqlTests : IDisposable
{
    public enum Kind : byte
    {
        Book = 1,
        Tool = 2,
    }

    public enum Size
    {
        Small,
        Large,
    }

    private class Sample
    {
        public int Id { get; set; }
        public long BigNumber { get; set; }
        public short Small { get; set; }
        public sbyte Tiny { get; set; }
        public byte UnsignedTiny { get; set; }
        public uint UnsignedInt { get; set; }
        public ulong UnsignedBig { get; set; }
        public Kind Kind { get; set; }
        public Kind SignedKind { get; set; }
        public Size Size { get; set; }
        public bool Flag { get; set; }
        public bool Bit { get; set; }
        public ulong Bits { get; set; }
        public decimal Amount { get; set; }
        public double Ratio { get; set; }
        public float Single { get; set; }
        public string? Name { get; set; }
        public string? ShortName { get; set; }
        public char Letter { get; set; }
        public DateTime LocalTime { get; set; }
        public DateTime Stamp { get; set; }
        public int Year { get; set; }
#if NET8_0_OR_GREATER
        public DateOnly Day { get; set; }
        public TimeOnly Clock { get; set; }
#else
        // .NET Framework has no DateOnly or TimeOnly: the columns hold a date and a time of day as DateTime and TimeSpan.
        public DateTime Day { get; set; }
        public TimeSpan Clock { get; set; }
#endif
        public TimeSpan Span { get; set; }
        public DateTimeOffset Moment { get; set; }
        public Guid Reference { get; set; }
        public byte[]? Blob { get; set; }
        public string? Document { get; set; }
        public int? MaybeInt { get; set; }
        public DateTime? MaybeDate { get; set; }
        public Kind? MaybeKind { get; set; }
        public Size? MaybeSize { get; set; }
        public bool? MaybeFlag { get; set; }
        public string? MaybeName { get; set; }
        public Guid? MaybeReference { get; set; }
        public DateTimeOffset? MaybeMoment { get; set; }
        public byte[]? MaybeBlob { get; set; }
        public TimeSpan? MaybeSpan { get; set; }
    }

    private record Product(int Id, string Name, int? MakerId);

    private record Maker(int Id, string Name);

    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("ISOMERACE_MYSQL")
        ?? "Server=localhost;Database=isomerace;User ID=isomerace;Password=isomerace";

    private static readonly Sample Expected = new()
    {
        Id = 1,
        BigNumber = 9_000_000_000,
        Small = -5,
        Tiny = -100,
        UnsignedTiny = 200,
        UnsignedInt = 4_000_000_000,
        UnsignedBig = ulong.MaxValue,
        Kind = Kind.Tool,
        SignedKind = Kind.Book,
        Size = Size.Large,
        Flag = true,
        Bit = true,
        Bits = 0b1010_1010,
        Amount = 149.9012m,
        Ratio = 0.125,
        Single = 2.5f,
        Name = "Ærlig æble \U0001F34E",
        ShortName = "plain",
        Letter = 'x',
        LocalTime = new DateTime(2011, 9, 8, 13, 1, 56).AddTicks(1234560),
        Stamp = new DateTime(2026, 12, 15, 10, 30, 0),
        Year = 2026,
#if NET8_0_OR_GREATER
        Day = new DateOnly(2026, 12, 15),
        Clock = new TimeOnly(13, 1, 56),
#else
        Day = new DateTime(2026, 12, 15),
        Clock = new TimeSpan(13, 1, 56),
#endif
        Span = new TimeSpan(3, 7, 8, 9).Negate(),
        Moment = new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.Zero),
        Reference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11"),
        Blob = [1, 2, 3],
        Document = """{"a": 1}""",
    };

    private readonly MySqlConnection _connection = new(ConnectionString);

    public MySqlTests()
    {
        _connection.Open();
        _connection.Execute("""
            create temporary table sample (
                id int primary key, big_number bigint, small smallint, tiny tinyint, unsigned_tiny tinyint unsigned,
                unsigned_int int unsigned, unsigned_big bigint unsigned, kind tinyint unsigned, signed_kind tinyint,
                size enum('small', 'large'), flag bool, bit bit(1), bits bit(8),
                amount decimal(18, 4), ratio double, single float,
                name text, short_name varchar(50), letter char(1),
                local_time datetime(6), stamp timestamp, year year, day date, clock time, span time, moment datetime(6),
                reference char(36), `blob` longblob, document json,
                maybe_int int, maybe_date datetime, maybe_kind tinyint unsigned, maybe_size enum('small', 'large'), maybe_flag bool,
                maybe_name text, maybe_reference char(36), maybe_moment datetime, maybe_blob blob, maybe_span time);

            create temporary table maker (id int primary key, name text);
            create temporary table product (id int primary key, name text, maker_id int);
            insert into maker values (1, 'Acme');
            insert into product values (1, 'Anvil', 1), (2, 'Manual', null);
            """);
    }

    public void Dispose() => _connection.Dispose();

    /// <summary>An enum goes in as its number: MySQL counts the names of an enum column from one, C# from zero.</summary>
    private const string Insert = """
        insert into sample values (
            @Id, @BigNumber, @Small, @Tiny, @UnsignedTiny, @UnsignedInt, @UnsignedBig, @Kind, @SignedKind,
            @Size + 1, @Flag, @Bit, @Bits, @Amount, @Ratio, @Single, @Name, @ShortName, @Letter,
            @LocalTime, @Stamp, @Year, @Day, @Clock, @Span, @Moment, @Reference, @Blob, @Document,
            @MaybeInt, @MaybeDate, @MaybeKind, @MaybeSize + 1, @MaybeFlag, @MaybeName, @MaybeReference, @MaybeMoment, @MaybeBlob, @MaybeSpan)
        """;

    private static void AssertSame(Sample expected, Sample actual)
    {
        foreach (System.Reflection.PropertyInfo property in typeof(Sample).GetProperties())
        {
            object? want = property.GetValue(expected), got = property.GetValue(actual);
            bool same = want is byte[] wantBytes && got is byte[] gotBytes ? wantBytes.SequenceEqual(gotBytes) : Equals(want, got);

            Assert.True(same, $"{property.Name}: expected {want}, was {got}");
        }
    }

    [Theory]
    [InlineData(CommandBehavior.Default)]
    [InlineData(CommandBehavior.SequentialAccess)]
    public void RoundTripsEveryCommonType(CommandBehavior behavior)
    {
        Assert.Equal(1, _connection.Execute(Insert, Expected));

        using MySqlCommand command = new("select * from sample", _connection);
        using MySqlDataReader reader = command.ExecuteReader(behavior);
        Sample actual = Assert.Single(Mapper<Sample>.MapAll(reader));

        AssertSame(Expected, actual);
    }

    [Fact]
    public void RoundTripsNulls()
    {
        Sample withNulls = new()
        {
            Id = 2, Letter = 'y', Year = 2000, SignedKind = Kind.Book,
            LocalTime = Expected.LocalTime, Stamp = Expected.Stamp, Moment = Expected.Moment, Day = Expected.Day,
        };

        _connection.Execute(Insert, withNulls);
        Sample actual = _connection.QuerySingle<Sample>("select * from sample where id = @Id", new { withNulls.Id });

        AssertSame(withNulls, actual);
    }

    [Fact]
    public async Task ReadsScalarsTuplesAndLooseRows()
    {
        _connection.Execute(Insert, Expected);

        Assert.Equal(Kind.Tool, _connection.ExecuteScalar<Kind>("select kind from sample"));
        Assert.Equal(Size.Large, _connection.ExecuteScalar<Size>("select size from sample"));
#if NET8_0_OR_GREATER
        Assert.Equal(Expected.Day, await _connection.QuerySingleAsync<DateOnly>("select day from sample"));
        Assert.Equal(Expected.Clock, await _connection.QuerySingleAsync<TimeOnly>("select clock from sample"));
#else
        Assert.Equal(Expected.Day, await _connection.QuerySingleAsync<DateTime>("select day from sample"));
#endif
        Assert.Equal(Expected.Moment, _connection.QuerySingle<DateTimeOffset>("select moment from sample"));
        Assert.Equal(Expected.Moment, _connection.QuerySingle<DateTimeOffset?>("select moment from sample"));
        Assert.Equal(Expected.Reference, _connection.QuerySingle<Guid>("select reference from sample"));
        Assert.Equal((1, "Ærlig æble \U0001F34E", (decimal?)149.9012m), _connection.QuerySingle<(int, string, decimal?)>(
            "select id, name, amount from sample"));
        Assert.Equal(9_000_000_000L, _connection.QuerySingle<Dictionary<string, object?>>("select * from sample")["BIG_NUMBER"]);
        Assert.Equal([1, 2, 3], _connection.Query<int>(
            "with recursive series (n) as (select 1 union all select n + 1 from series where n < 3) select n from series order by n"));
        Assert.Equal(1L, _connection.ExecuteScalar<long>("select count(*) from sample"));
        Assert.Equal(3, _connection.ExecuteScalar<int>("select sum(id) from product"));
    }

    private class Flags
    {
        public bool Truth { get; set; }
        public bool Falsehood { get; set; }
        public int Number { get; set; }
        public bool Computed { get; set; }
    }

    [Fact]
    public void ATinyintOfOneAndANumberAndACountReadAsABool()
    {
        _connection.Execute("""
            create temporary table flags (truth tinyint(1), falsehood bool, number tinyint(1));
            insert into flags values (1, 0, 1);
            """);

        Flags flags = _connection.QuerySingle<Flags>("select truth, falsehood, number, 1 = 1 as computed from flags");

        Assert.True(flags.Truth);
        Assert.False(flags.Falsehood);
        Assert.Equal(1, flags.Number);
        Assert.True(flags.Computed);

        // The provider reads one as a bool, whatever number is in it.
        _connection.Execute("update flags set number = 5");
        Assert.Equal(1, _connection.QuerySingle<int>("select number from flags"));
    }

    [Fact]
    public void ExpandsCollectionsAndKeepsLongStrings()
    {
        string longText = new('é', 9000);

        Assert.Equal(["Anvil", "Manual"], _connection.Query<string>(
            "select name from product where id in @ids order by id", new { ids = new[] { 1, 2, 7 } }));
        Assert.Equal(["Manual"], _connection.Query<string>(
            "select name from product where id in @ids", new { ids = new List<int> { 2 } }));
        Assert.Empty(_connection.Query<string>("select name from product where id in @ids", new { ids = Array.Empty<int>() }));
        Assert.Equal(["Anvil", "Manual"], _connection.Query<string>(
            "select name from product where id not in @ids order by id", new { ids = Array.Empty<int>() }));
        Assert.Equal(["Anvil"], _connection.Query<string>(
            "select name from product where name in @names", new QueryParameters().Add("names", new[] { "Anvil", "x" })));
        Assert.Equal(longText, _connection.ExecuteScalar<string>("select @text", new { text = longText }));
    }

    [Fact]
    public void BindsNullsWhereTheTypeMustBeKnown()
    {
        string? noName = null;
        int? noNumber = null;

        Assert.Equal(2, _connection.ExecuteScalar<int>(
            "select count(*) from product where @name is null and @number is null", new { name = noName, number = noNumber }));
        Assert.Equal(["Manual"], _connection.Query<string>(
            "select name from product where maker_id <=> @maker", new { maker = noNumber }));
    }

    /// <summary>Procedures are not temporary in MySQL: each test makes one under a name of its own.</summary>
    private static string ProcedureName() => "isomerace_" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task ReadsOutputParametersAndSeveralResultsOfAProcedure()
    {
        string procedure = ProcedureName();
        _connection.Execute($"""
            create procedure {procedure}(in id_wanted int, out name_found varchar(50), inout doubled int)
            begin
                select name into name_found from product where id = id_wanted;
                set doubled = doubled * 2;
                select id from product order by id;
                select name from maker;
            end
            """);

        try
        {
            QueryParameters Parameters() => new QueryParameters(new { id_wanted = 1 })
                .Add("name_found", dbType: DbType.String, direction: ParameterDirection.Output, size: 50)
                .Add("doubled", 21, dbType: DbType.Int32, direction: ParameterDirection.InputOutput);

            QueryParameters parameters = Parameters();
            List<int> ids = _connection.Query<int>(procedure, parameters, commandType: CommandType.StoredProcedure);

            Assert.Equal([1, 2], ids);
            Assert.Equal("Anvil", parameters.Get<string>("name_found"));
            Assert.Equal(42, parameters.Get<int>("@doubled"));

            parameters = Parameters();
            using (MultipleResults results = _connection.QueryMultiple(procedure, parameters, commandType: CommandType.StoredProcedure))
            {
                Assert.Equal([1, 2], results.Read<int>());
                Assert.Equal(["Acme"], results.Read<string>());
            }

            Assert.Equal("Anvil", parameters.Get<string>("name_found"));

            parameters = Parameters();
            await _connection.ExecuteAsync(procedure, parameters, commandType: CommandType.StoredProcedure);
            Assert.Equal(42, parameters.Get<int>("doubled"));
        }
        finally
        {
            _connection.Execute($"drop procedure {procedure}");
        }
    }

    /// <summary>A moment whose clock in UTC is not that of any zone's here, unless this machine's zone is UTC.</summary>
    private static readonly DateTimeOffset Noon = new(2026, 7, 1, 12, 0, 0, TimeSpan.FromHours(5));

    private const string Moments = """
        create temporary table moments (id int primary key, at datetime, stamped timestamp null);
        insert into moments values (1, '2026-07-01 07:00:00', null);
        """;

    private sealed record Moment(int Id, DateTimeOffset At, DateTimeOffset? Stamped);

    [Fact]
    public async Task ADatetimeIsTakenAsUtcAlsoAsAScalarAndAsAnOutputParameter()
    {
        _connection.Execute(Moments);
        const string sql = "select at from moments";

        Assert.Equal(Noon, _connection.QuerySingle<DateTimeOffset>(sql));
        Assert.Equal(Noon, _connection.ExecuteScalar<DateTimeOffset>(sql));
        Assert.Equal(Noon, _connection.ExecuteScalar<DateTimeOffset?>(sql));
        Assert.Equal(Noon, await _connection.ExecuteScalarAsync<DateTimeOffset>(sql));
        Assert.Null(_connection.ExecuteScalar<DateTimeOffset?>("select stamped from moments"));
        Assert.Equal(Noon.UtcDateTime.Ticks, _connection.ExecuteScalar<DateTime>(sql).Ticks);

        string procedure = ProcedureName();
        _connection.Execute($"create procedure {procedure}(out found datetime, inout later datetime) begin select at into found from moments; set later = later + interval 1 hour; end");

        try
        {
            QueryParameters parameters = new QueryParameters()
                .Add("found", dbType: DbType.DateTime, direction: ParameterDirection.Output)
                .Add("later", Noon, direction: ParameterDirection.InputOutput);
            _connection.Execute(procedure, parameters, commandType: CommandType.StoredProcedure);

            Assert.Equal(Noon, parameters.Get<DateTimeOffset>("found"));
            Assert.Equal(Noon, parameters.Get<DateTimeOffset?>("found"));
            Assert.Equal(Noon.AddHours(1), parameters.Get<DateTimeOffset>("later"));
        }
        finally
        {
            _connection.Execute($"drop procedure {procedure}");
        }

        // A parameter that only goes in is what the caller gave it, and a DateTime of no kind is then in the machine's zone.
        DateTime given = new(2026, 7, 1, 7, 0, 0);
        QueryParameters input = new QueryParameters().Add("at", given);
        _connection.Execute("select @at", input);
        Assert.Equal(new DateTimeOffset(given), input.Get<DateTimeOffset>("at"));
    }

    [Fact]
    public async Task ADatetimeIsTakenAsUtcBehindAConnectionWhoseReadersAreOfAnotherClass()
    {
        _connection.Execute(Moments);
        const string sql = "select id, at, stamped from moments";
        Moment expected = new(1, Noon, null);
        using ProfiledConnection profiled = new(_connection);

        Assert.Equal([expected], profiled.Query<Moment>(sql));
        Assert.Equal([expected], await profiled.QueryAsync<Moment>(sql));
        Assert.Equal(expected, profiled.QuerySingle<Moment>(sql));
        Assert.Equal(expected, await profiled.QuerySingleAsync<Moment>(sql));
        Assert.Equal([expected], profiled.QueryUnbuffered<Moment>(sql));
        Assert.Equal([(1, Noon)], profiled.Query<int, DateTimeOffset, (int, DateTimeOffset)>(
            "select id, at from moments", (id, at) => (id, at), splitOn: "at"));
        Assert.Equal(Noon, profiled.ExecuteScalar<DateTimeOffset>("select at from moments"));

        await foreach (Moment moment in profiled.QueryUnbufferedAsync<Moment>(sql))
        {
            Assert.Equal(expected, moment);
        }

        using (MultipleResults results = profiled.QueryMultiple(sql + "; " + sql))
        {
            Assert.Equal([expected], results.Read<Moment>());
            Assert.Equal([expected], await results.ReadAsync<Moment>());
        }

        await using (MultipleResults results = await profiled.QueryMultipleAsync(sql))
        {
            Assert.Equal(expected, results.ReadFirstOrDefault<Moment>());
        }

        AssertEveryTypeIsReadAsWithoutTheWrapper(profiled);
    }

    private void AssertEveryTypeIsReadAsWithoutTheWrapper(ProfiledConnection profiled)
    {
        profiled.Execute(Insert, Expected);

        AssertSame(Expected, profiled.QuerySingle<Sample>("select * from sample"));
    }

    [Fact]
    public void ADatetimeInAReaderOfAnotherClassOrInATableIsInTheMachinesZone()
    {
        _connection.Execute(Moments);
        DateTimeOffset local = new(new DateTime(2026, 7, 1, 7, 0, 0));
        using MySqlCommand command = new("select at from moments", _connection);

        using (ProfiledReader reader = new(command.ExecuteReader()))
        {
            Assert.Equal([local], Mapper<DateTimeOffset>.MapAll(reader));
        }

        using MySqlDataReader rows = command.ExecuteReader();
        DataTable table = new();
        table.Load(rows);
        Assert.Equal([local], Mapper<DateTimeOffset>.MapAll(table));
    }

    [Fact]
    public async Task MapsJoinsMultipleResultsAndTransactions()
    {
        const string join = "select p.*, m.* from product p left join maker m on m.id = p.maker_id order by p.id";

        var pairs = _connection.Query<Product, Maker, (string, string?)>(join, (product, maker) => (product.Name, maker?.Name));
        var pairsAsync = await _connection.QueryAsync<Product, Maker, (string, string?)>(join, (product, maker) => (product.Name, maker?.Name));

        Assert.Equal([("Anvil", "Acme"), ("Manual", null)], pairs);
        Assert.Equal(pairs, pairsAsync);

        using (MultipleResults results = _connection.QueryMultiple("select * from maker; select * from product order by id"))
        {
            Assert.Equal([new Maker(1, "Acme")], results.Read<Maker>());
            Assert.Equal([new Product(1, "Anvil", 1), new Product(2, "Manual", null)], results.Read<Product>());
        }

#if !NETFRAMEWORK
        await using (MySqlTransaction transaction = await _connection.BeginTransactionAsync())
#else
        using (MySqlTransaction transaction = await _connection.BeginTransactionAsync())
#endif
        {
            Assert.Equal(2, await _connection.ExecuteAsync("delete from product", transaction: transaction));
            Assert.Equal(0, _connection.ExecuteScalar<int>("select count(*) from product", transaction: transaction));
            await transaction.RollbackAsync();
        }

        Assert.Equal(2, _connection.ExecuteScalar<int>("select count(*) from product"));
        List<string> streamed = [];
        await foreach (string name in _connection.QueryUnbufferedAsync<string>("select name from product order by id"))
        {
            streamed.Add(name);
        }

        Assert.Equal(["Anvil", "Manual"], streamed);
        Assert.Equal(["Anvil", "Manual"], _connection.QueryUnbuffered<string>("select name from product order by id"));
    }

    private class Brand
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public List<Ware> Products { get; set; } = [];
    }

    private class Ware
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    [Fact]
    public async Task AnUnbufferedQueryFoldsAJoinAsTheBufferedOneDoes()
    {
        _connection.Execute("insert into maker values (2, 'Bolt'); insert into product values (3, 'Hammer', 1);");
        const string sql = """
            select m.id, m.name, p.id as products_id, p.name as products_name
            from maker m left join product p on p.maker_id = m.id order by m.id, p.id
            """;

        List<Brand> buffered = _connection.Query<Brand>(sql);
        List<Brand> streamed = [];
        await foreach (Brand brand in _connection.QueryUnbufferedAsync<Brand>(sql))
        {
            streamed.Add(brand);
        }

        Assert.Equal(["1:Acme[1:Anvil,3:Hammer]", "2:Bolt[]"], streamed.Select(Shape));
        Assert.Equal(buffered.Select(Shape), streamed.Select(Shape));
    }

    private static string Shape(Brand brand)
        => $"{brand.Id}:{brand.Name}[{string.Join(",", brand.Products.Select(ware => $"{ware.Id}:{ware.Name}"))}]";

    [Fact]
    public void ExecutesOncePerElement()
    {
        int inserted = _connection.Execute(
            "insert into maker values (@Id, @Name)", new[] { new Maker(2, "Bolt"), new Maker(3, "Cog") });

        Assert.Equal(2, inserted);
        Assert.Equal(["Acme", "Bolt", "Cog"], _connection.Query<string>("select name from maker order by id"));
    }

    [Fact]
    public void SaysWhichColumnFailed()
    {
        DataException exception = Assert.Throws<DataException>(
            () => _connection.Query<Product>("select 'not a number' as id, 'x' as name, cast(null as signed) as maker_id"));

        Assert.StartsWith("Column 'id' (String) could not be read into parameter 'Id' of Product", exception.Message);
    }
}
