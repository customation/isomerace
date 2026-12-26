using System.Data;
using System.Data.Common;
using System.Text;
using IsomerAce;
using IsomerAce.Data;
using IsomerAce.UnitTests;
using Microsoft.Data.Sqlite;

// Not in IsomerAce.UnitTests, as for the other documents: the lines are written as a caller outside the library writes them.
namespace CsvWritingDocumentation;

/// <summary>The lines that write a CSV file in docs/csv.md, docs/mapper.md and the README, as they are written there.</summary>
public sealed class CsvWritingDocumentationTests : IDisposable
{
    public sealed class Product
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public decimal Price { get; set; }
    }

    /// <summary>What the documents call <c>response.Body</c>: no synchronous write or flush.</summary>
    private sealed class Response
    {
        public CsvWritingKit.AwaitedStream Body { get; } = new();
    }

    private const string Expected = "Id,Name,Price\r\n1,Anvil,12.50\r\n2,\"Rope, 10 m\",3\r\n";

    private static readonly List<Product> products = [new() { Id = 1, Name = "Anvil", Price = 12.50m }, new() { Id = 2, Name = "Rope, 10 m", Price = 3m }];

    private readonly string _path = CsvWritingKit.NewPath();

    public void Dispose() => File.Delete(_path);

    private static DbDataReader Reader()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Rows.Add(1, "Anvil", 12.50m);
        table.Rows.Add(2, "Rope, 10 m", 3m);
        return table.CreateDataReader();
    }

    private static void Same(List<Product> read)
        => Assert.Equal(products.Select(product => (product.Id, product.Name, product.Price)), read.Select(product => (product.Id, product.Name, product.Price)));

    [Fact]
    public void WhatIsWrittenToTextAndBytes()
    {
        string csv = Mapper.WriteAll(products, Csv.ToText());
        byte[] utf8 = Mapper.WriteAll(products, Csv.ToUtf8());
        Assert.Equal(Expected, csv);
        Assert.Equal(Expected, Encoding.UTF8.GetString(utf8));

        Product product = products[0];
        string one =
            Mapper.Write(product, Csv.ToText());
        Assert.Equal("Id,Name,Price\r\n1,Anvil,12.50\r\n", one);
    }

    [Fact]
    public void WhatIsWrittenToAFileAndAStream()
    {
        long rows = Mapper.WriteAll(products, Csv.ToFile(_path));
        Assert.Equal(2, rows);
        Assert.Equal(Expected, File.ReadAllText(_path));

        using MemoryStream stream = new();
        using DbDataReader reader = Reader();
        Mapper.WriteAll(reader, Csv.To(stream));
        Assert.Equal(Expected, Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task WhatIsWrittenWithoutBlocking()
    {
        CancellationToken cancellationToken = CancellationToken.None;
        Response response = new();
        using DbDataReader reader = Reader();
        await Mapper.WriteAllAsync(reader, Csv.To(response.Body), cancellationToken);
        Assert.Equal(Expected, Encoding.UTF8.GetString(response.Body.ToArray()));

        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();
        connection.Execute("create table Product (Id integer, Name text, Price text)");
        connection.BulkInsert("Product", products);
        const string sql = "select Id, Name, Price from Product order by Id";
        await Mapper.WriteAllAsync(connection.QueryUnbufferedAsync<Product>(sql), Csv.ToFile(_path), cancellationToken);
        Same(Mapper<Product>.MapAll(Csv.File(_path)));
    }

    [Fact]
    public void TheSameOptionsReadItBack()
    {
        CsvOptions options = new() { Delimiter = ';' };
        Mapper.WriteAll(products, Csv.ToFile(_path, options));
        List<Product> same = Mapper<Product>.MapAll(Csv.File(_path, options));
        Same(same);
        Assert.StartsWith("Id;Name;Price\r\n", File.ReadAllText(_path));
    }

    [Fact]
    public void TheMarkIsWrittenWhereTheEncodingHasOne()
    {
        CsvOptions options = new() { Encoding = Encoding.UTF8 };
        Mapper.WriteAll(products, Csv.ToFile(_path, options));
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(_path).Take(3));
    }

    [Fact]
    public void TheOrdersAreWrittenToAFile()
    {
        List<Product> orders = products;
        Mapper.WriteAll(orders, Csv.ToFile(_path));
        Assert.Equal(Expected, File.ReadAllText(_path));
    }

    /// <summary>
    /// The lines the documents show are lines this class runs, apart from the path: each is looked for in the
    /// document and in this file, both of which are built into the folder the tests run from.
    /// </summary>
    [Theory]
    [InlineData("string csv = Mapper.WriteAll(products, Csv.ToText());")]
    [InlineData("byte[] utf8 = Mapper.WriteAll(products, Csv.ToUtf8());")]
    [InlineData("long rows = Mapper.WriteAll(products, Csv.ToFile(\"products.csv\"));")]
    [InlineData("Mapper.WriteAll(reader, Csv.To(stream));")]
    [InlineData("Mapper.Write(product, Csv.ToText());")]
    [InlineData("await Mapper.WriteAllAsync(reader, Csv.To(response.Body), cancellationToken);")]
    [InlineData("await Mapper.WriteAllAsync(connection.QueryUnbufferedAsync<Product>(sql), Csv.ToFile(\"products.csv\"), cancellationToken);")]
    [InlineData("CsvOptions options = new() { Delimiter = ';' };")]
    [InlineData("Mapper.WriteAll(products, Csv.ToFile(\"products.csv\", options));")]
    [InlineData("List<Product> same = Mapper<Product>.MapAll(Csv.File(\"products.csv\", options));")]
    public void TheDocumentShowsTheLine(string line) => ShownAndRun(line, "docs/csv.md");

    [Theory]
    [InlineData("docs/csv.md")]
    [InlineData("docs/mapper.md")]
    [InlineData("README.md")]
    public void EachDocumentShowsTheOrders(string document) => ShownAndRun("Mapper.WriteAll(orders, Csv.ToFile(\"orders.csv\"));", document);

    private static void ShownAndRun(string line, string document)
    {
        string documents = Path.Combine(AppContext.BaseDirectory, "Documents");
        Assert.Contains(line, File.ReadAllText(Path.Combine(documents, document)));

        string run = line.Replace("\"products.csv\"", "_path").Replace("\"orders.csv\"", "_path");
        string[] code = File.ReadAllLines(Path.Combine(documents, $"{nameof(CsvWritingDocumentationTests)}.cs"));
        Assert.Contains(code, written => !written.Contains("InlineData") && written.Contains(run));
    }
}
