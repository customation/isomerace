using System.Data;
using System.Data.Common;
using System.Text;
using IsomerAce;
using IsomerAce.Data;
using IsomerAce.Json;
using Microsoft.Data.Sqlite;

// Not in IsomerAce.UnitTests: inside a namespace under IsomerAce the name Json means the namespace
// IsomerAce.Json. The examples of the documents are written as a caller outside the library writes them.
namespace FrontDocumentation;

/// <summary>The examples of README.md, docs/mapper.md, docs/csv.md and docs/objects.md that use the front, as they are written there.</summary>
[Collection("JsonElementRegistration")]
public sealed class FrontDocumentationTests : IDisposable
{
    public enum Kind
    {
        Book = 1,
        Tool = 2,
    }

    public sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    public sealed class LineDto
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    public sealed class OrderDto
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<LineDto> Lines { get; set; } = [];
    }

    public sealed class Product
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public Kind Kind { get; set; }

        public decimal Price { get; set; }
    }

    public sealed class Person
    {
        public string? Name { get; set; }

        public int Age { get; set; }
    }

    public sealed class Customer
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private const string OrderText = """{"id":7,"customer":"Ada","lines":[{"id":1,"product":"Anvil","quantity":2}]}""";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    private readonly List<string> _files = [];

    public FrontDocumentationTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Orders (Id integer primary key, Customer text);
            create table Lines (Id integer primary key, OrderId integer, Product text, Quantity integer);
            create table Product (Id integer primary key, Name text not null, Kind integer not null default 1, Price real not null default 0);
            create table Customer (Id integer primary key, Name text);
            insert into Orders values (1, 'Ada'), (2, 'Bob');
            insert into Lines values (10, 1, 'Anvil', 2), (11, 1, 'Rope', 1), (12, 2, 'Saw', 3);
            insert into Product values (1, 'Anvil', 2, 12.5), (2, 'Manual', 1, 5), (3, 'Hammer', 2, 20);
            insert into Customer values (1, 'Ada'), (2, 'Bob');
            """);
    }

    public void Dispose()
    {
        _connection.Dispose();

        foreach (string path in _files)
        {
            File.Delete(path);
        }
    }

    private string TempFile(string text)
    {
        string path = Path.Combine(Path.GetTempPath(), "isomerace-docs-" + Guid.NewGuid().ToString("N") + ".csv");
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
        _files.Add(path);
        return path;
    }

    private static MemoryStream Utf8(string text) => new(new UTF8Encoding(false).GetBytes(text));

    private DbDataReader Reader(string sql)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private const string Join = """
        select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
        from Orders o left join Lines l on l.OrderId = o.Id order by o.Id, l.Id
        """;

    // ---- README.md ----------------------------------------------------------------------------

    [Fact]
    public async Task TheFirstLookOfTheReadme()
    {
        string text = OrderText;
        byte[] utf8 = Encoding.UTF8.GetBytes("[" + OrderText + "," + OrderText + "]");
        using MemoryStream stream = Utf8("[" + OrderText + "," + OrderText + "]");
        string ordersCsv = TempFile("Id,Customer,LinesId,LinesProduct\n1,Ada,10,Anvil\n1,Ada,11,Rope\n2,Bob,12,Saw\n");
        using MemoryStream body = Utf8("Id,Customer,LinesId,LinesProduct\n1,Ada,10,Anvil\n2,Bob,12,Saw\n");
        string productsCsv = TempFile("Id,Name,Kind,Price\n10,Pliers,2,7.5\n11,Atlas,1,30\n");
        CancellationToken cancellationToken = CancellationToken.None;
        using MemoryStream responseBody = new();

        Order order = Mapper<Order>.Map(Json.From(text));
        List<Order> all = Mapper<Order>.MapAll(Json.From(utf8));
        int streamedFromJson = 0;

        foreach (Order o in Mapper<Order>.Stream(Json.From(stream)))
        {
            streamedFromJson++;
        }

        List<Order> fromFile = [];

        foreach (Order o in Mapper<Order>.Stream(Csv.File(ordersCsv)))
        {
            fromFile.Add(o);
        }

        List<Order> fromBody = [];

        await foreach (Order o in Mapper<Order>.StreamAsync(Csv.From(body), cancellationToken))
        {
            fromBody.Add(o);
        }

        OrderDto dto = Mapper<OrderDto>.Map(order);
        Order copy = Mapper<Order>.DeepCopy(order);

        string json = Mapper.Write(order, Json.ToText());
        List<Order> orders = all;
        Mapper.WriteAll(orders, Json.To(responseBody));
        using DbDataReader reader = Reader("select Id, Customer from Orders order by Id");
        using MemoryStream asyncBody = new();
        await Mapper.WriteAllAsync(reader, Json.To(asyncBody), cancellationToken);

        long id = 1;
        List<Order> rows = _connection.Query<Order>("select * from Orders where Id = @id", new { id });
        long written = _connection.BulkInsert("Product", Csv.File(productsCsv));

        Assert.Equal((7, "Ada", "Anvil"), (order.Id, order.Customer, order.Lines[0].Product));
        Assert.Equal(2, all.Count);
        Assert.Equal(2, streamedFromJson);
        Assert.Equal([2, 1], fromFile.Select(o => o.Lines.Count));
        Assert.Equal([1, 2], fromBody.Select(o => o.Id));
        Assert.Equal(("Ada", 2, 1), (dto.Customer, dto.Lines[0].Quantity, dto.Lines.Count));
        Assert.NotSame(order, copy);
        Assert.NotSame(order.Lines[0], copy.Lines[0]);
        Assert.Equal("""{"Id":7,"Customer":"Ada","Lines":[{"Id":1,"Product":"Anvil","Quantity":2}]}""", json);
        Assert.StartsWith("[{\"Id\":7", Encoding.UTF8.GetString(responseBody.ToArray()));
        Assert.Equal("""[{"Id":1,"Customer":"Ada"},{"Id":2,"Customer":"Bob"}]""", Encoding.UTF8.GetString(asyncBody.ToArray()));
        Assert.Equal("Ada", Assert.Single(rows).Customer);
        Assert.Equal(2, written);
    }

    [Fact]
    public void TheJoinAndTheParametersOfTheReadme()
    {
        List<Order> orders = _connection.Query<Order>("""
            select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
            from Orders o left join Lines l on l.OrderId = o.Id
            """);

        List<Product> tools = _connection.Query<Product>(
            "select * from Product where Kind = @kind and Id in @ids",
            new { kind = Kind.Tool, ids = new[] { 1, 2, 3 } });

        Assert.Equal([2, 1], orders.Select(order => order.Lines.Count));
        Assert.Equal(["Anvil", "Hammer"], tools.Select(tool => tool.Name));
    }

    [Fact]
    public void WhatYouAlreadyHoldIsMappedByTheMapper()
    {
        Dictionary<string, object?> values = new() { ["Name"] = "Ada", ["Age"] = "36" };
        using DbDataReader reader = Reader("select Id, Name from Customer order by Id");

        Person person = Mapper<Person>.Map(values);
        List<Customer> customers = Mapper<Customer>.MapAll(reader);

        Assert.Equal(("Ada", 36), (person.Name, person.Age));
        Assert.Equal(["Ada", "Bob"], customers.Select(customer => customer.Name));
    }

    // ---- docs/mapper.md -----------------------------------------------------------------------

    [Fact]
    public async Task TheStoryOfTheMapperPage()
    {
        string path = TempFile("Id,Customer,LinesId,LinesProduct\n1,Ada,10,Anvil\n1,Ada,11,Rope\n");
        using MemoryStream body = Utf8("Id,Customer\n3,Cy\n");
        using MemoryStream stream = Utf8("[" + OrderText + "]");
        byte[] utf8 = Encoding.UTF8.GetBytes("[" + OrderText + "]");
        using MemoryStream response = new();
        CancellationToken cancellationToken = default;
        int id = 1;
        string sql = "select * from Orders where Id = @id";
        string text = OrderText;

        Order order = Mapper<Order>.Map(Json.From(text));
        List<Order> all = Mapper<Order>.MapAll(Json.From(utf8));
        int one = 0;

        foreach (Order o in Mapper<Order>.Stream(Json.From(stream))) { one++; }

        List<Order> fromFile = [.. Mapper<Order>.Stream(Csv.File(path))];
        List<Order> fromBody = [];

        await foreach (Order o in Mapper<Order>.StreamAsync(Csv.From(body), cancellationToken)) { fromBody.Add(o); }

        OrderDto dto = Mapper<OrderDto>.Map(order);
        Order copy = Mapper<Order>.DeepCopy(order);
        string json = Mapper.Write(order, Json.ToText());
        List<Order> orders = all;
        using MemoryStream target = new();
        Mapper.WriteAll(orders, Json.To(target));
        using DbDataReader reader = Reader("select Id, Customer from Orders order by Id");
        await Mapper.WriteAllAsync(reader, Json.To(response), cancellationToken);
        List<Order> rows = _connection.Query<Order>(sql, new { id });
        _connection.BulkInsert("Product", Csv.File(TempFile("Id,Name\n20,Wrench\n")));

        Assert.Equal(1, one);
        Assert.Equal(2, Assert.Single(fromFile).Lines.Count);
        Assert.Equal("Cy", Assert.Single(fromBody).Customer);
        Assert.Equal(("Ada", 1), (dto.Customer, dto.Lines.Count));
        Assert.Equal(7, copy.Id);
        Assert.StartsWith("{\"Id\":7", json);
        Assert.Equal(1, Assert.Single(rows).Id);
        Assert.StartsWith("[{\"Id\":7", Encoding.UTF8.GetString(target.ToArray()));
        Assert.Equal("Wrench", _connection.ExecuteScalar<string>("select Name from Product where Id = 20"));
        Assert.Equal("""[{"Id":1,"Customer":"Ada"},{"Id":2,"Customer":"Bob"}]""", Encoding.UTF8.GetString(response.ToArray()));
    }

    [Fact]
    public async Task WhatTheMapperMakesATFromOnTheMapperPage()
    {
        Order order = new() { Id = 1, Customer = "Ada", Lines = [new Line { Id = 1, Product = "Anvil", Quantity = 2 }] };
        Dictionary<string, object?> values = new() { ["Name"] = "Ada", ["Age"] = 36 };
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "Ada");
        table.Rows.Add(2, "Bob");
        DataRow dataRow = table.Rows[0];
        Customer existing = new() { Name = "old" };
        using DbDataReader reader = Reader("select Id, Name from Customer order by Id");
        using DbDataReader other = Reader("select Id, Name from Customer order by Id");
        using DbDataReader third = Reader("select Id, Name from Customer order by Id");

        OrderDto dto = Mapper<OrderDto>.Map(order);
        Person person = Mapper<Person>.Map(values);
        Customer customer = Mapper<Customer>.Map(dataRow);
        Mapper<Customer>.Map(dataRow, existing);
        List<Customer> fromTable = Mapper<Customer>.MapAll(table);
        List<Customer> customers = Mapper<Customer>.MapAll(reader);
        List<Customer> awaited = await Mapper<Customer>.MapAllAsync(other);
        List<Customer> streamed = [];

        foreach (Customer next in Mapper<Customer>.Stream(third)) { streamed.Add(next); }

        Assert.Equal("Anvil", dto.Lines[0].Product);
        Assert.Equal(36, person.Age);
        Assert.Equal("Ada", customer.Name);
        Assert.Equal((1, "Ada"), (existing.Id, existing.Name));
        Assert.Equal(2, fromTable.Count);
        Assert.Equal(2, customers.Count);
        Assert.Equal(2, awaited.Count);
        Assert.Equal(2, streamed.Count);
    }

    [Fact]
    public void LookingAMethodUpOnceOnTheMapperPage()
    {
        using DbDataReader reader = Reader("select Id, Name from Customer order by Id");
        Func<DbDataReader, Customer> read = Mapper<Customer>.For(reader);

        List<Customer> all = [];

        while (reader.Read())
        {
            all.Add(read(reader));
        }

        OrderDto sample = new() { Id = 5, Customer = "Cy" };
        Func<OrderDto, Order> toOrder = Mapper<Order>.For<OrderDto>();
        Func<object, OrderDto> byClass = Mapper<OrderDto>.For<object>(new Order { Id = 1 });

        Assert.Equal(["Ada", "Bob"], all.Select(customer => customer.Name));
        Assert.Equal("Cy", toOrder(sample).Customer);
        Assert.Equal(9, byClass(new Order { Id = 9 }).Id);
    }

    [Fact]
    public void StreamingFlatObjectsOnTheMapperPage()
    {
        List<FlatLine> flatLines =
        [
            new() { Id = 1, Customer = "Ada", LinesId = 10, LinesProduct = "Anvil" },
            new() { Id = 1, Customer = "Ada", LinesId = 11, LinesProduct = "Rope" },
            new() { Id = 2, Customer = "Bob", LinesId = 12, LinesProduct = "Saw" },
        ];
        List<Order> orders = [];

        foreach (Order next in Mapper<Order>.Stream(flatLines)) { orders.Add(next); }

        Assert.Equal([2, 1], orders.Select(order => order.Lines.Count));
    }

    public sealed class FlatLine
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public int LinesId { get; set; }

        public string? LinesProduct { get; set; }
    }

    [Fact]
    public void AProjectionInsideAQueryOnTheMapperPage()
    {
        IQueryable<Order> query = new[] { new Order { Id = 1, Customer = "Ada" }, new Order { Id = 2, Customer = "Bob" } }.AsQueryable();

        List<OrderDto> dtos = Mapper<OrderDto>.Project(query.Where(order => order.Id > 1)).ToList();

        Assert.Equal("Bob", Assert.Single(dtos).Customer);
    }

    // ---- docs/csv.md --------------------------------------------------------------------------

    [Fact]
    public async Task TheCsvPage()
    {
        string path = TempFile("Id,Customer,LinesId,LinesProduct\n1,Ada,10,Anvil\n1,Ada,11,Rope\n2,Bob,12,Saw\n");
        using MemoryStream body = Utf8("Id,Customer\n1,Ada\n2,Bob\n");
        List<Order> streamed = [];

        foreach (Order order in Mapper<Order>.Stream(Csv.File(path))) { streamed.Add(order); }

        List<Order> all = Mapper<Order>.MapAll(Csv.File(path));
        Order? first = Mapper<Order>.Map(Csv.File(path));
        List<Order> awaited = [];

        await foreach (Order order in Mapper<Order>.StreamAsync(Csv.From(body))) { awaited.Add(order); }

        using (CsvReader reader = Csv.File(path).Open())
        {
            Assert.Equal(["Id", "Customer", "LinesId", "LinesProduct"], Enumerable.Range(0, reader.FieldCount).Select(reader.GetName));
        }

        Assert.Equal([2, 1], streamed.Select(order => order.Lines.Count));
        Assert.Equal([2, 1], all.Select(order => order.Lines.Count));
        Assert.Equal(1, first!.Id);
        Assert.Equal(["Ada", "Bob"], awaited.Select(order => order.Customer));
    }

    [Fact]
    public void ACsvStreamIsLeftOpenWhenItIsGivenSo()
    {
        MemoryStream stream = Utf8("Id,Name\n1,Anvil\n");

        Assert.Single(Mapper<Customer>.MapAll(Csv.From(stream, leaveOpen: true)));

        Assert.True(stream.CanRead);
    }

    [Fact]
    public void ACsvFileWithoutRowsGivesTheDefaultOfTheTypeToMap()
    {
        string path = TempFile("Id,Name\n");

        Assert.Null(Mapper<Customer>.Map(Csv.File(path)));
        Assert.Empty(Mapper<Customer>.MapAll(Csv.File(path)));
    }

    [Fact]
    public void TheTwoHalvesOfTheCsvPageOnTheirOwn()
    {
        string path = TempFile("Id,Name,Kind,Price\n10,Pliers,2,7.5\n");
        using SqliteConnection target = new("Data Source=:memory:");
        target.Open();
        target.Execute("create table Orders (Id integer primary key, Customer text)");
        List<Order> objects = [new Order { Id = 5, Customer = "Cy" }];

        long rows = _connection.BulkInsert("Product", Csv.File(path));
        long written = target.BulkInsert("Orders", objects);

        Assert.Equal((1, 1), (rows, written));
        Assert.Equal("Pliers", _connection.ExecuteScalar<string>("select Name from Product where Id = 10"));
    }

    [Fact]
    public void OptionsOfTheCsvPageAreGivenToTheFile()
    {
        string path = TempFile("1;Anvil;12.5\n");
        CsvOptions options = new() { Delimiter = ';', HasHeader = false, Columns = ["Id", "Name", "Price"] };

        Product product = Assert.Single(Mapper<Product>.MapAll(Csv.File(path, options)));

        Assert.Equal((1, "Anvil", 12.5m), (product.Id, product.Name, product.Price));
    }

    // ---- docs/objects.md ----------------------------------------------------------------------

    [Fact]
    public void AnObjectDeclaredAsObjectIsMappedAsTheClassItIsOnTheObjectsPage()
    {
        object someObject = new Order { Id = 4, Customer = "Cy" };

        OrderDto fromObject = Mapper<OrderDto>.Map(someObject);

        Assert.Equal(("Cy", 4), (fromObject.Customer, fromObject.Id));
    }

    [Fact]
    public void ADictionaryDeclaredAsDynamicIsGivenATypeLater()
    {
        object dynamicRow = new Dictionary<string, object?> { ["Name"] = "Ada", ["Age"] = 36 };

        Person person = Mapper<Person>.Map(dynamicRow);

        Assert.Equal(36, person.Age);
    }
}
