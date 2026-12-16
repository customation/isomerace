using Customation.IsomerAce.Data;
using Npgsql;
using System.Data;

namespace Customation.IsomerAce.IntegrationTests;

/// <summary>
/// The library on PostgreSQL. Needs a server: the connection string comes from
/// the environment variable ISOMERACE_POSTGRES, and defaults to a local
/// database, user and password all named isomerace. Every table it creates
/// is temporary. Column names are snake_case, as is usual there.
/// </summary>
public sealed class PostgresTests : IDisposable
{
    public enum Kind : byte
    {
        Book = 1,
        Tool = 2,
    }

    private class Sample
    {
        public int Id { get; set; }
        public long BigNumber { get; set; }
        public short Small { get; set; }
        public Kind Kind { get; set; }
        public bool Flag { get; set; }
        public decimal Amount { get; set; }
        public double Ratio { get; set; }
        public float Single { get; set; }
        public string? Name { get; set; }
        public string? ShortName { get; set; }
        public DateTime LocalTime { get; set; }
        public DateTime UtcTime { get; set; }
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
        public int[]? Numbers { get; set; }
        public string[]? Tags { get; set; }
        public string? Document { get; set; }
        public int? MaybeInt { get; set; }
        public DateTime? MaybeDate { get; set; }
        public Kind? MaybeKind { get; set; }
        public string? MaybeName { get; set; }
        public byte[]? MaybeBlob { get; set; }
        public TimeSpan? MaybeSpan { get; set; }
    }

    private record Product(int Id, string Name, int? MakerId);

    private record Maker(int Id, string Name);

    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("ISOMERACE_POSTGRES")
        ?? "Host=localhost;Database=isomerace;Username=isomerace;Password=isomerace";

    private static readonly Sample Expected = new()
    {
        Id = 1,
        BigNumber = 9_000_000_000,
        Small = -5,
        Kind = Kind.Tool,
        Flag = true,
        Amount = 149.9012m,
        Ratio = 0.125,
        Single = 2.5f,
        Name = "Ærlig æble",
        ShortName = "plain",
        LocalTime = new DateTime(2011, 9, 8, 13, 1, 56).AddTicks(1234560),
        UtcTime = new DateTime(2026, 12, 15, 10, 30, 0, DateTimeKind.Utc),
#if NET8_0_OR_GREATER
        Day = new DateOnly(2026, 12, 15),
        Clock = new TimeOnly(13, 1, 56),
#else
        Day = new DateTime(2026, 12, 15),
        Clock = new TimeSpan(13, 1, 56),
#endif
        Span = new TimeSpan(3, 7, 8, 9),
        Moment = new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.Zero),
        Reference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11"),
        Blob = [1, 2, 3],
        Numbers = [3, 1, 2],
        Tags = ["a", "b"],
        Document = """{"a": 1}""",
    };

    private readonly NpgsqlConnection _connection = new(ConnectionString);

    public PostgresTests()
    {
        _connection.Open();
        _connection.Execute("""
            create temp table sample (
                id integer primary key, big_number bigint, small smallint, kind smallint, flag boolean,
                amount numeric(18, 4), ratio double precision, single real,
                name text, short_name varchar(50),
                local_time timestamp, utc_time timestamptz, day date, clock time, span interval, moment timestamptz,
                reference uuid, blob bytea, numbers integer[], tags text[], document jsonb,
                maybe_int integer, maybe_date timestamp, maybe_kind smallint,
                maybe_name text, maybe_blob bytea, maybe_span interval);

            create temp table maker (id integer primary key, name text);
            create temp table product (id integer primary key, name text, maker_id integer);
            insert into maker values (1, 'Acme');
            insert into product values (1, 'Anvil', 1), (2, 'Manual', null);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private const string Insert = """
        insert into sample values (
            @Id, @BigNumber, @Small, @Kind, @Flag, @Amount, @Ratio, @Single, @Name, @ShortName,
            @LocalTime, @UtcTime, @Day, @Clock, @Span, @Moment, @Reference, @Blob, @Numbers, @Tags, @Document::jsonb,
            @MaybeInt, @MaybeDate, @MaybeKind, @MaybeName, @MaybeBlob, @MaybeSpan)
        """;

    private static void AssertSame(Sample expected, Sample actual)
    {
        foreach (System.Reflection.PropertyInfo property in typeof(Sample).GetProperties())
        {
            object? want = property.GetValue(expected), got = property.GetValue(actual);
            bool same = want is Array wantItems && got is Array gotItems
                ? wantItems.Cast<object>().SequenceEqual(gotItems.Cast<object>())
                : Equals(want, got);

            Assert.True(same, $"{property.Name}: expected {want}, was {got}");
        }
    }

    [Theory]
    [InlineData(CommandBehavior.Default)]
    [InlineData(CommandBehavior.SequentialAccess)]
    public void RoundTripsEveryCommonType(CommandBehavior behavior)
    {
        Assert.Equal(1, _connection.Execute(Insert, Expected));

        using NpgsqlCommand command = new("select * from sample", _connection);
        using NpgsqlDataReader reader = command.ExecuteReader(behavior);
        Sample actual = Assert.Single(Mapper<Sample>.MapAll(reader));

        AssertSame(Expected, actual);
        Assert.Equal(DateTimeKind.Utc, actual.UtcTime.Kind);
    }

    [Fact]
    public void RoundTripsNulls()
    {
        Sample withNulls = new() { Id = 2, LocalTime = Expected.LocalTime, UtcTime = Expected.UtcTime, Moment = Expected.Moment };

        _connection.Execute(Insert, withNulls);
        Sample actual = _connection.QuerySingle<Sample>("select * from sample where id = @Id", new { withNulls.Id });

        AssertSame(withNulls, actual);
    }

    [Fact]
    public async Task ReadsScalarsTuplesAndLooseRows()
    {
        _connection.Execute(Insert, Expected);

        Assert.Equal(Kind.Tool, _connection.ExecuteScalar<Kind>("select kind from sample"));
#if NET8_0_OR_GREATER
        Assert.Equal(Expected.Day, await _connection.QuerySingleAsync<DateOnly>("select day from sample"));
#else
        Assert.Equal(Expected.Day, await _connection.QuerySingleAsync<DateTime>("select day from sample"));
#endif
        Assert.Equal(Expected.Moment, _connection.QuerySingle<DateTimeOffset>("select moment from sample"));
        Assert.Equal(Expected.Reference, _connection.QuerySingle<Guid>("select reference from sample"));
        Assert.Equal((1, "Ærlig æble", (decimal?)149.9012m), _connection.QuerySingle<(int, string, decimal?)>(
            "select id, name, amount from sample"));
        Assert.Equal(9_000_000_000L, _connection.QuerySingle<Dictionary<string, object?>>("select * from sample")["BIG_NUMBER"]);
        Assert.Equal([1, 2, 3], _connection.Query<int>("select generate_series(1, 3)"));
        Assert.Equal(3L, _connection.ExecuteScalar<long>("select count(*) from generate_series(1, 3)"));
        Assert.Equal([3, 1, 2], _connection.QuerySingle<int[]>("select numbers from sample"));
    }

    [Fact]
    public void PassesCollectionsAsArrays()
    {
        Assert.Equal(["Anvil", "Manual"], _connection.Query<string>(
            "select name from product where id = any(@ids) order by id", new { ids = new[] { 1, 2, 7 } }));
        Assert.Equal(["Manual"], _connection.Query<string>(
            "select name from product where id = any(@ids)", new { ids = new List<int> { 2 } }));
        Assert.Empty(_connection.Query<string>(
            "select name from product where id = any(@ids)", new { ids = Array.Empty<int>() }));
        Assert.Equal(["Anvil"], _connection.Query<string>(
            "select name from product where name = any(@names)", new QueryParameters().Add("names", new[] { "Anvil", "x" })));
    }

    [Fact]
    public void BindsNullsWhereTheTypeMustBeKnown()
    {
        string? noName = null;
        int? noNumber = null;

        Assert.Equal(2, _connection.ExecuteScalar<int>(
            "select count(*) from product where @name is null and @number is null", new { name = noName, number = noNumber }));
        Assert.Equal(["Manual"], _connection.Query<string>(
            "select name from product where maker_id is not distinct from @maker", new { maker = noNumber }));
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
        await using (NpgsqlTransaction transaction = await _connection.BeginTransactionAsync())
#else
        using (NpgsqlTransaction transaction = (NpgsqlTransaction)await _connection.BeginTransactionAsync())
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

    private class Tagged
    {
        public int Id { get; set; }
        public List<int>? Numbers { get; set; }
        public HashSet<string>? Tags { get; set; }
        public long[]? Wide { get; set; }
    }

    [Fact]
    public void ArrayColumnsFillCollections()
    {
        _connection.Execute(Insert, Expected);

        Tagged tagged = _connection.QuerySingle<Tagged>("select id, numbers, tags, numbers as wide from sample");

        Assert.Equal([3, 1, 2], tagged.Numbers);
        Assert.Equal(["a", "b"], tagged.Tags!.Order());
        Assert.Equal([3L, 1L, 2L], tagged.Wide!);
    }

    [Fact]
    public void SaysWhichColumnFailed()
    {
        DataException exception = Assert.Throws<DataException>(
            () => _connection.Query<Product>("select 'not a number' as id, 'x' as name, null::integer as maker_id"));

        Assert.StartsWith("Column 'id' (String) could not be read into parameter 'Id' of Product", exception.Message);
    }
}
