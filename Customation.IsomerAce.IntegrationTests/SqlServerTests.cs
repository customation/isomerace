using Customation.IsomerAce.Data;
using Microsoft.Data.SqlClient;
using System.Data;

namespace Customation.IsomerAce.IntegrationTests;

/// <summary>
/// The library on SQL Server. Needs a server: the connection string comes from
/// the environment variable ISOMERACE_SQLSERVER, and defaults to the local
/// default instance with Windows authentication. Everything it creates is
/// temporary (#tables, #procedures) or dropped again (one table type in tempdb).
/// </summary>
public sealed class SqlServerTests : IDisposable
{
    public enum Kind : byte
    {
        Book = 1,
        Tool = 2,
    }

    private class Sample
    {
        public int Id { get; set; }
        public long Big { get; set; }
        public short Small { get; set; }
        public Kind Kind { get; set; }
        public bool Flag { get; set; }
        public decimal Amount { get; set; }
        public decimal Cash { get; set; }
        public double Ratio { get; set; }
        public float Single { get; set; }
        public string? Name { get; set; }
        public string? Ansi { get; set; }
        public char Letter { get; set; }
        public DateTime Old { get; set; }
        public DateTime Precise { get; set; }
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
        public int? MaybeInt { get; set; }
        public DateTime? MaybeDate { get; set; }
        public Kind? MaybeKind { get; set; }
        public string? MaybeName { get; set; }
        public byte[]? MaybeBlob { get; set; }
    }

    private record Product(int Id, string Name, int? MakerId);

    private record Maker(int Id, string Name);

    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("ISOMERACE_SQLSERVER")
        ?? "Server=.;Database=tempdb;Integrated Security=true;TrustServerCertificate=true";

    private static readonly Sample Expected = new()
    {
        Id = 1,
        Big = 9_000_000_000,
        Small = -5,
        Kind = Kind.Tool,
        Flag = true,
        Amount = 149.9012m,
        Cash = 19.50m,
        Ratio = 0.125,
        Single = 2.5f,
        Name = "Ærlig æble",
        Ansi = "plain",
        Letter = 'x',
        Old = new DateTime(2011, 9, 8, 13, 1, 56),
        Precise = new DateTime(2026, 12, 15, 10, 30, 0).AddTicks(1234567),
#if NET8_0_OR_GREATER
        Day = new DateOnly(2026, 12, 15),
        Clock = new TimeOnly(13, 1, 56),
#else
        Day = new DateTime(2026, 12, 15),
        Clock = new TimeSpan(13, 1, 56),
#endif
        Span = new TimeSpan(7, 8, 9),
        Moment = new DateTimeOffset(2026, 12, 15, 10, 30, 0, TimeSpan.FromHours(1)),
        Reference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11"),
        Blob = [1, 2, 3],
    };

    private readonly SqlConnection _connection = new(ConnectionString);

    /// <summary>The columns here are datetime2; left to itself the provider sends datetime and rounds.</summary>
    static SqlServerTests() => ParameterConversions.UseType<SqlParameter, DateTime>(DbType.DateTime2);

    public SqlServerTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table #Sample (
                Id int primary key, Big bigint, Small smallint, Kind tinyint, Flag bit,
                Amount decimal(18, 4), Cash money, Ratio float, Single real,
                Name nvarchar(50), Ansi varchar(50), Letter nchar(1),
                Old datetime, Precise datetime2, Day date, Clock time, Span time, Moment datetimeoffset,
                Reference uniqueidentifier, Blob varbinary(max),
                MaybeInt int null, MaybeDate datetime2 null, MaybeKind tinyint null,
                MaybeName nvarchar(50) null, MaybeBlob varbinary(max) null);

            create table #Maker (Id int primary key, Name nvarchar(50));
            create table #Product (Id int primary key, Name nvarchar(50), MakerId int null);
            insert into #Maker values (1, N'Acme');
            insert into #Product values (1, N'Anvil', 1), (2, N'Manual', null);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private const string Insert = """
        insert into #Sample values (
            @Id, @Big, @Small, @Kind, @Flag, @Amount, @Cash, @Ratio, @Single, @Name, @Ansi, @Letter,
            @Old, @Precise, @Day, @Clock, @Span, @Moment, @Reference, @Blob,
            @MaybeInt, @MaybeDate, @MaybeKind, @MaybeName, @MaybeBlob)
        """;

    private static void AssertSame(Sample expected, Sample actual)
    {
        foreach (System.Reflection.PropertyInfo property in typeof(Sample).GetProperties())
        {
            Assert.True(
                Equals(property.GetValue(expected), property.GetValue(actual))
                    || (property.GetValue(expected) is byte[] bytes && bytes.SequenceEqual((byte[])property.GetValue(actual)!)),
                $"{property.Name}: expected {property.GetValue(expected)}, was {property.GetValue(actual)}");
        }
    }

    [Theory]
    [InlineData(CommandBehavior.Default)]
    [InlineData(CommandBehavior.SequentialAccess)]
    public void RoundTripsEveryCommonType(CommandBehavior behavior)
    {
        Assert.Equal(1, _connection.Execute(Insert, Expected));

        using SqlCommand command = new("select * from #Sample", _connection);
        using SqlDataReader reader = command.ExecuteReader(behavior);
        Sample actual = Assert.Single(Mapper<Sample>.MapAll(reader));

        AssertSame(Expected, actual);
    }

    [Fact]
    public void RoundTripsNulls()
    {
        Sample withNulls = new() { Id = 2, Name = null, Blob = null, Old = Expected.Old, Precise = Expected.Precise, Letter = 'y' };

        _connection.Execute(Insert, withNulls);
        Sample actual = _connection.QuerySingle<Sample>("select * from #Sample where Id = @Id", new { withNulls.Id });

        AssertSame(withNulls, actual);
    }

    [Fact]
    public async Task ReadsScalarsTuplesAndLooseRows()
    {
        _connection.Execute(Insert, Expected);

        Assert.Equal(Kind.Tool, _connection.ExecuteScalar<Kind>("select Kind from #Sample"));
#if NET8_0_OR_GREATER
        Assert.Equal(Expected.Day, await _connection.QuerySingleAsync<DateOnly>("select Day from #Sample"));
#else
        Assert.Equal(Expected.Day, await _connection.QuerySingleAsync<DateTime>("select Day from #Sample"));
#endif
        Assert.Equal(Expected.Moment, _connection.QuerySingle<DateTimeOffset>("select Moment from #Sample"));
        Assert.Equal((1, "Ærlig æble", (decimal?)149.9012m), _connection.QuerySingle<(int, string, decimal?)>(
            "select Id, Name, Amount from #Sample"));
        Assert.Equal(9_000_000_000L, _connection.QuerySingle<Dictionary<string, object?>>("select * from #Sample")["big"]);
        Assert.Equal([1, 2, 3], _connection.Query<int>("select value from (values (1), (2), (3)) v(value) order by value"));
    }

    [Fact]
    public void ExpandsCollectionsAndKeepsLongStrings()
    {
        string longText = new('é', 9000);

        Assert.Equal(["Anvil", "Manual"], _connection.Query<string>(
            "select Name from #Product where Id in @ids order by Id", new { ids = new[] { 1, 2, 7 } }));
        Assert.Empty(_connection.Query<string>("select Name from #Product where Id in @ids", new { ids = Array.Empty<int>() }));
        Assert.Equal(longText, _connection.ExecuteScalar<string>("select @text", new { text = longText }));
        Assert.Equal(4000, _connection.ExecuteScalar<int>(
            "select max_length / 2 from sys.dm_exec_describe_first_result_set(N'select @p as p', N'@p nvarchar(4000)', 0)"));
    }

    [Fact]
    public void ReadsOutputParametersAndReturnValues()
    {
        _connection.Execute("""
            create procedure #Describe @id int, @name nvarchar(50) output, @doubled int output as
            begin
                select @name = Name from #Product where Id = @id;
                set @doubled = @id * 2;
                select Id from #Product order by Id;
                return 42;
            end
            """);

        QueryParameters parameters = new QueryParameters(new { id = 1 })
            .Add("name", dbType: DbType.String, direction: ParameterDirection.Output, size: 50)
            .Add("doubled", dbType: DbType.Int32, direction: ParameterDirection.Output)
            .Add("result", dbType: DbType.Int32, direction: ParameterDirection.ReturnValue);

        List<int> ids = _connection.Query<int>("#Describe", parameters, commandType: CommandType.StoredProcedure);

        Assert.Equal([1, 2], ids);
        Assert.Equal("Anvil", parameters.Get<string>("name"));
        Assert.Equal(2, parameters.Get<int>("@doubled"));
        Assert.Equal(42, parameters.Get<int>("result"));
    }

    [Fact]
    public void PassesTablesAsParameters()
    {
        const string typeName = "dbo.IsomerAceTestIdList";
        _connection.Execute($"if type_id('{typeName}') is null create type {typeName} as table (Id int primary key)");

        try
        {
            DataTable ids = new();
            ids.Columns.Add("Id", typeof(int));
            ids.Rows.Add(2);
            ids.Rows.Add(1);

            List<string> names = _connection.Query<string>(
                "select p.Name from #Product p join @ids i on i.Id = p.Id order by p.Id",
                new { ids = ids.AsTableValuedParameter(typeName) });
            int count = _connection.ExecuteScalar<int>(
                "select count(*) from @ids", new QueryParameters().Add("ids", ids.AsTableValuedParameter(typeName)));

            Assert.Equal(["Anvil", "Manual"], names);
            Assert.Equal(2, count);
        }
        finally
        {
            _connection.Execute($"drop type {typeName}");
        }
    }

    [Fact]
    public async Task MapsJoinsMultipleResultsAndTransactions()
    {
        const string join = "select p.*, m.* from #Product p left join #Maker m on m.Id = p.MakerId order by p.Id";

        var pairs = _connection.Query<Product, Maker, (string, string?)>(join, (product, maker) => (product.Name, maker?.Name));
        var pairsAsync = await _connection.QueryAsync<Product, Maker, (string, string?)>(join, (product, maker) => (product.Name, maker?.Name));

        Assert.Equal([("Anvil", "Acme"), ("Manual", null)], pairs);
        Assert.Equal(pairs, pairsAsync);

        using (MultipleResults results = _connection.QueryMultiple("select * from #Maker; select * from #Product order by Id"))
        {
            Assert.Equal([new Maker(1, "Acme")], results.Read<Maker>());
            Assert.Equal([new Product(1, "Anvil", 1), new Product(2, "Manual", null)], results.Read<Product>());
        }

        using (SqlTransaction transaction = _connection.BeginTransaction())
        {
            Assert.Equal(2, await _connection.ExecuteAsync("delete from #Product", transaction: transaction));
            Assert.Equal(0, _connection.ExecuteScalar<int>("select count(*) from #Product", transaction: transaction));
            transaction.Rollback();
        }

        Assert.Equal(2, _connection.ExecuteScalar<int>("select count(*) from #Product"));
        List<string> streamed = [];
        await foreach (string name in _connection.QueryUnbufferedAsync<string>("select Name from #Product order by Id"))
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
        _connection.Execute("insert into #Maker values (2, N'Bolt'); insert into #Product values (3, N'Hammer', 1);");
        const string sql = """
            select m.Id, m.Name, p.Id as ProductsId, p.Name as ProductsName
            from #Maker m left join #Product p on p.MakerId = m.Id order by m.Id, p.Id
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

    private class Town
    {
        public string? Name { get; set; }
        public string? Country { get; set; }
    }

    private class Buyer
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public Town? Town { get; set; }
    }

    private class Sale
    {
        public int Id { get; set; }
        public int BuyerId { get; set; }
        public Buyer? Buyer { get; set; }
        public decimal Amount { get; set; }
    }

    [Theory]
    [InlineData(CommandBehavior.Default)]
    [InlineData(CommandBehavior.SequentialAccess)]
    public void BuildsNestedObjectsFromPrefixedColumnsInColumnOrder(CommandBehavior behavior)
    {
        // The nested columns lie between and after the sale's own: all are read in ordinal order.
        using SqlCommand command = new("""
            select 1 as Id, N'Oslo' as buyer_town_name, 7 as BuyerId, N'Ada' as BuyerName, cast(12.5 as decimal(9, 2)) as Amount, cast(null as nvarchar(10)) as BuyerTownCountry
            union all
            select 2, null, 8, null, 3, null
            """, _connection);
        using SqlDataReader reader = command.ExecuteReader(behavior);

        List<Sale> sales = Mapper<Sale>.MapAll(reader);

        Assert.Equal((1, 7, 12.5m), (sales[0].Id, sales[0].BuyerId, sales[0].Amount));
        Assert.Equal("Ada", sales[0].Buyer!.Name);
        Assert.Equal("Oslo", sales[0].Buyer!.Town!.Name);
        Assert.Null(sales[0].Buyer!.Town!.Country);
        Assert.Equal((2, 8, 3m), (sales[1].Id, sales[1].BuyerId, sales[1].Amount));
        Assert.Null(sales[1].Buyer);
    }

    [Fact]
    public void SaysWhichColumnFailed()
    {
        DataException exception = Assert.Throws<DataException>(
            () => _connection.Query<Product>("select N'not a number' as Id, N'x' as Name, null as MakerId"));

        Assert.StartsWith("Column 'Id' (String) could not be read into parameter 'Id' of Product", exception.Message);
    }
}
