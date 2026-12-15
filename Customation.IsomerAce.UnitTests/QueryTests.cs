using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Data;

namespace Customation.IsomerAce.UnitTests;

/// <summary>The connection extension methods, on SQLite.</summary>
public sealed class QueryTests : IDisposable
{
    public enum Kind
    {
        Book = 1,
        Tool = 2,
    }

    private record Product(int Id, string Name, Kind Kind, decimal Price, int? MakerId);

    private record Maker(int Id, string Name, int? CountryId);

    private record Country(int Id, string Name);

    private readonly record struct Money(decimal Amount);

    private class Priced
    {
        public string? Name { get; set; }
        public Money Price { get; set; }
    }

    /// <summary>
    /// A named in-memory database lives as long as one connection to it is
    /// open, so tests can open and close others.
    /// </summary>
    private readonly string _connectionString = $"Data Source=file:{Guid.NewGuid():N}?mode=memory&cache=shared";
    private readonly SqliteConnection _keepAlive;
    private readonly SqliteConnection _connection;

    public QueryTests()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
        _connection = new SqliteConnection(_connectionString);

        _keepAlive.Execute("""
            create table Country (Id integer primary key, Name text not null);
            create table Maker (Id integer primary key, Name text not null, CountryId integer);
            create table Product (Id integer primary key, Name text not null, Kind integer not null, Price text not null, MakerId integer);
            insert into Country values (1, 'Norway');
            insert into Maker values (1, 'Acme', 1), (2, 'Bolt', null);
            insert into Product values
                (1, 'Anvil', 2, '149.90', 1), (2, 'Hammer', 2, '19.50', 2), (3, 'Manual', 1, '5', null);
            """);
    }

    public void Dispose()
    {
        _connection.Dispose();
        _keepAlive.Dispose();
    }

    [Fact]
    public void QueriesWithParametersFromAnObject()
    {
        List<Product> tools = _connection.Query<Product>(
            "select * from Product where Kind = @kind and Price > @MinPrice and Name like @pattern order by Id",
            new { kind = Kind.Tool, MinPrice = 10m, pattern = "%m%" });

        Assert.Equal([new Product(2, "Hammer", Kind.Tool, 19.50m, 2)], tools);
        Assert.Equal(ConnectionState.Closed, _connection.State);
    }

    [Fact]
    public void LeavesAnOpenConnectionOpen()
    {
        _connection.Open();

        Assert.Equal(3, _connection.Query<int>("select Id from Product").Count);
        Assert.Equal(ConnectionState.Open, _connection.State);
    }

    [Fact]
    public void BindsNullsAndNullableValues()
    {
        int? none = null;
        string? noName = null;

        Assert.Equal([3], _connection.Query<int>(
            "select Id from Product where MakerId is @maker and @name is null", new { maker = none, name = noName }));
        Assert.Equal([1], _connection.Query<int>(
            "select Id from Product where MakerId = @maker", new { maker = (int?)1 }));
    }

    [Fact]
    public void ExpandsCollectionsForIn()
    {
        const string sql = "select Name from Product where Id in @ids order by Id";

        Assert.Equal(["Anvil", "Manual"], _connection.Query<string>(sql, new { ids = new[] { 1, 3 } }));
        Assert.Equal(["Hammer"], _connection.Query<string>(sql, new { ids = new List<long> { 2 } }));
        Assert.Empty(_connection.Query<string>(sql, new { ids = Array.Empty<int>() }));
        Assert.Equal(["Manual"], _connection.Query<string>(
            "select Name from Product where Kind in @kinds and Id in @ids", new { kinds = new[] { Kind.Book }, ids = new[] { 1, 3 } }));
    }

    [Fact]
    public void TakesParametersFromADictionary()
    {
        Dictionary<string, object?> parameters = new() { ["id"] = 2, ["kind"] = Kind.Tool };

        Assert.Equal("Hammer", _connection.QuerySingle<string>("select Name from Product where Id = @id and Kind = @kind", parameters));
    }

    [Fact]
    public void ReturnsOneRow()
    {
        const string byId = "select * from Product where Id = @id";
        const string all = "select * from Product order by Id";

        Assert.Equal("Anvil", _connection.QueryFirst<Product>(all).Name);
        Assert.Equal("Hammer", _connection.QuerySingle<Product>(byId, new { id = 2 }).Name);
        Assert.Null(_connection.QueryFirstOrDefault<Product>(byId, new { id = 9 }));
        Assert.Null(_connection.QuerySingleOrDefault<Product>(byId, new { id = 9 }));
        Assert.Equal(0, _connection.QueryFirstOrDefault<int>("select Id from Product where Id = 9"));

        Assert.Throws<InvalidOperationException>(() => _connection.QueryFirst<Product>(byId, new { id = 9 }));
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingle<Product>(byId, new { id = 9 }));
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingle<Product>(all));
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingleOrDefault<Product>(all));
    }

    [Fact]
    public async Task QueriesAsynchronously()
    {
        const string byId = "select * from Product where Id = @id";

        List<Product> all = await _connection.QueryAsync<Product>("select * from Product order by Id");
        Product first = await _connection.QueryFirstAsync<Product>(byId, new { id = 1 });
        Product? none = await _connection.QuerySingleOrDefaultAsync<Product>(byId, new { id = 9 });
        int count = await _connection.ExecuteScalarAsync<int>("select count(*) from Product");

        Assert.Equal(["Anvil", "Hammer", "Manual"], all.Select(product => product.Name));
        Assert.Equal("Anvil", first.Name);
        Assert.Null(none);
        Assert.Equal(3, count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _connection.QuerySingleAsync<Product>("select * from Product"));
        Assert.Equal(ConnectionState.Closed, _connection.State);
    }

    [Fact]
    public async Task StreamsRows()
    {
        const string sql = "select Name from Product where Id >= @from order by Id";
        List<string> names = [];

        foreach (string name in _connection.QueryUnbuffered<string>(sql, new { from = 2 }))
        {
            Assert.Equal(ConnectionState.Open, _connection.State);
            names.Add(name);
        }

        await foreach (string name in _connection.QueryUnbufferedAsync<string>(sql, new { from = 3 }))
        {
            names.Add(name);
        }

        Assert.Equal(["Hammer", "Manual", "Manual"], names);
        Assert.Equal("Hammer", _connection.QueryUnbuffered<string>(sql, new { from = 2 }).First());
        Assert.Equal(ConnectionState.Closed, _connection.State);
    }

    [Fact]
    public async Task ExecutesCommands()
    {
        const string insert = "insert into Country values (@Id, @Name)";

        Assert.Equal(1, _connection.Execute(insert, new Country(2, "Sweden")));
        Assert.Equal(2, _connection.Execute(insert, new[] { new Country(3, "Denmark"), new Country(4, "Finland") }));
        Assert.Equal(1, await _connection.ExecuteAsync(insert, new { Id = 5, Name = "Iceland" }));
        Assert.Equal(2, await _connection.ExecuteAsync("delete from Country where Id in @ids", new { ids = new[] { 4, 5 } }));

        Assert.Equal(["Norway", "Sweden", "Denmark"], _connection.Query<string>("select Name from Country order by Id"));
    }

    [Fact]
    public void RunsInsideATransaction()
    {
        _connection.Open();

        using (SqliteTransaction transaction = _connection.BeginTransaction())
        {
            _connection.Execute("delete from Product", transaction: transaction);
            Assert.Equal(0, _connection.ExecuteScalar<int>("select count(*) from Product", transaction: transaction));
        }

        Assert.Equal(3, _connection.ExecuteScalar<int>("select count(*) from Product"));
    }

    [Fact]
    public void ReadsScalars()
    {
        Assert.Equal(3L, _connection.ExecuteScalar<long>("select count(*) from Product"));
        Assert.Equal(149.90m, _connection.ExecuteScalar<decimal>("select Price from Product where Id = 1"));
        Assert.Equal(Kind.Book, _connection.ExecuteScalar<Kind>("select Kind from Product where Id = 3"));
        Assert.Null(_connection.ExecuteScalar<int?>("select MakerId from Product where Id = 3"));
        Assert.Null(_connection.ExecuteScalar<string>("select Name from Product where Id = 9"));
    }

    [Fact]
    public async Task ReadsMultipleResults()
    {
        const string sql = "select * from Country; select * from Maker order by Id; select count(*) from Product";

        using (MultipleResults results = _connection.QueryMultiple(sql))
        {
            Assert.Equal([new Country(1, "Norway")], results.Read<Country>());
            Assert.Equal(["Acme", "Bolt"], results.Read<Maker>().Select(maker => maker.Name));
            Assert.Equal(3, results.ReadFirstOrDefault<int>());
            Assert.Throws<InvalidOperationException>(() => results.Read<int>());
        }

        await using (MultipleResults results = await _connection.QueryMultipleAsync(sql))
        {
            Assert.Single(await results.ReadAsync<Country>());
            Assert.Equal(2, (await results.ReadAsync<Maker>()).Count);
        }

        Assert.Equal(ConnectionState.Closed, _connection.State);
    }

    [Fact]
    public void MapsJoinedObjects()
    {
        const string sql = """
            select p.*, m.*, c.*
            from Product p left join Maker m on m.Id = p.MakerId left join Country c on c.Id = m.CountryId
            order by p.Id
            """;

        var pairs = _connection.Query<Product, Maker, (string Product, string? Maker)>(
            sql, (product, maker) => (product.Name, maker?.Name));
        var triples = _connection.Query<Product, Maker, Country, (string Product, string? Maker, string? Country)>(
            sql, (product, maker, country) => (product.Name, maker?.Name, country?.Name), splitOn: "Id,Id");

        Assert.Equal([("Anvil", "Acme"), ("Hammer", "Bolt"), ("Manual", null)], pairs);
        Assert.Equal([("Anvil", "Acme", "Norway"), ("Hammer", "Bolt", null), ("Manual", null, null)], triples);
        Assert.Throws<ArgumentException>(() => _connection.Query<Product, Maker, int>(sql, (_, _) => 0, splitOn: "Nope"));
    }

    [Fact]
    public async Task MapsManyJoinedObjectsAndAsynchronously()
    {
        const string sql = """
            select p.*, m.*, c.*, p.Id, p.Name
            from Product p left join Maker m on m.Id = p.MakerId left join Country c on c.Id = m.CountryId
            order by p.Id
            """;

        var four = _connection.Query<Product, Maker, Country, (int Id, string Name), string>(
            sql, (product, maker, country, again) => $"{product.Name}/{maker?.Name}/{country?.Name}/{again.Name}");
        var pairs = await _connection.QueryAsync<Product, Maker, string>(
            sql, (product, maker) => $"{product.Name}/{maker?.Name}");
        var threes = await _connection.QueryAsync<Product, Maker, Country, string>(
            sql, (product, maker, country) => $"{product.Name}/{maker?.Name}/{country?.Name}", new { unused = 1 });

        Assert.Equal(["Anvil/Acme/Norway/Anvil", "Hammer/Bolt//Hammer", "Manual///Manual"], four);
        Assert.Equal(["Anvil/Acme", "Hammer/Bolt", "Manual/"], pairs);
        Assert.Equal(["Anvil/Acme/Norway", "Hammer/Bolt/", "Manual//"], threes);
    }

    [Fact]
    public void TakesParametersBuiltOneByOne()
    {
        QueryParameters parameters = new QueryParameters(new { kind = Kind.Tool })
            .Add("@ids", new[] { 1, 2, 3 })
            .Add("minPrice", 20m, DbType.Decimal)
            .Add("minPrice", 100m, DbType.Decimal)
            .AddAll(new Dictionary<string, object?> { ["pattern"] = "A%" });

        List<string> names = _connection.Query<string>(
            "select Name from Product where Kind = @kind and Id in @ids and cast(Price as real) > @minPrice and Name like @pattern",
            parameters);

        Assert.Equal(["Anvil"], names);
        Assert.Equal(100m, parameters.Get<decimal>("@MinPrice"));
        Assert.Throws<ArgumentException>(() => parameters.Get<int>("nope"));
    }

    private readonly record struct Sku(string Code);

    private class SkuFilter
    {
        public Sku Name { get; set; }
        public Sku? Other { get; set; }
    }

    [Fact]
    public void ConvertsParametersWithRegisteredConversions()
    {
        ParameterConversions.Add<Sku, string>(sku => sku.Code);
        const string sql = "select Id from Product where Name = @Name and @Other is null";

        Assert.Equal([2], _connection.Query<int>(sql, new SkuFilter { Name = new Sku("Hammer") }));
        Assert.Equal([2], _connection.Query<int>(sql, new { Name = new Sku("Hammer"), Other = (Sku?)null }));
        Assert.Equal([1, 2], _connection.Query<int>(
            "select Id from Product where Name in @names order by Id", new { names = new[] { new Sku("Hammer"), new Sku("Anvil") } }));
        Assert.Equal([2], _connection.Query<int>(
            "select Id from Product where Name = @name", new Dictionary<string, object?> { ["name"] = new Sku("Hammer") }));
    }

    [Fact]
    public void ReadsTuplesByPosition()
    {
        List<(int Id, string Name, decimal? Price)> rows = _connection.Query<(int, string, decimal?)>(
            "select Id, Name, case when Id = 3 then null else Price end from Product order by Id");

        Assert.Equal([(1, "Anvil", 149.90m), (2, "Hammer", 19.50m), (3, "Manual", null)], rows);
    }

    [Fact]
    public void ReadsRowsWithoutAType()
    {
        const string sql = "select Id, Name, MakerId from Product where Id = 3";

        Dictionary<string, object?> row = _connection.QuerySingle<Dictionary<string, object?>>(sql);
        dynamic loose = _connection.QuerySingle<dynamic>(sql);

        Assert.Equal(3L, row["id"]);
        Assert.Equal("Manual", row["Name"]);
        Assert.Null(row["MakerId"]);
        Assert.Equal("Manual", (string)loose.Name);
        Assert.Null(loose.MakerId);
    }

    [Fact]
    public void AppliesRegisteredConversions()
    {
        MapperConversions.Add<string, Money>(text => new Money(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture)));

        List<Priced> priced = _connection.Query<Priced>("select Name, Price from Product order by Id");
        List<Money> prices = _connection.Query<Money>("select Price from Product order by Id");

        Assert.Equal(new Money(149.90m), priced[0].Price);
        Assert.Equal([new Money(149.90m), new Money(19.50m), new Money(5m)], prices);
    }
}
