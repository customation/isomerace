using IsomerAce.Data;
using Microsoft.Data.SqlClient;
using System.Text;
using System.Text.Json;

namespace IsomerAce.IntegrationTests;

using Json = IsomerAce.Json.Json;

/// <summary>
/// JSON on SQL Server: a query written straight to a stream, and a JSON
/// array streamed into a bulk insert. Needs a server: the connection string
/// comes from the environment variable ISOMERACE_SQLSERVER, and defaults as in
/// <see cref="SqlServerTests"/>. The table is temporary.
/// </summary>
public sealed class JsonSqlServerTests : IDisposable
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

    /// <summary>The columns are named and ordered as the properties of the objects: the JSON of the rows then reads as that of the objects.</summary>
    private const string Select = "select Id, Big, Amount, Flag, Moment, Reference, Name, Note, Maybe from #JsonSample order by Id";

    private readonly SqlConnection _connection = new(ConnectionString);

    public JsonSqlServerTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table #JsonSample (
                Id int identity(1, 1) primary key, Big bigint, Amount decimal(18, 4), Flag bit, Moment datetime2,
                Reference uniqueidentifier, Name nvarchar(50), Note nvarchar(50) null, Maybe int null);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private static List<Item> Items(int count) =>
    [
        .. Enumerable.Range(0, count).Select(index => new Item
        {
            Big = 9_000_000_000 + index,
            Amount = index * 1.25m,
            Flag = index % 2 == 0,
            Moment = new DateTime(2011, 9, 8, 13, 1, 56).AddMinutes(index),
            Reference = new Guid(index, 0, 0, [1, 2, 3, 4, 5, 6, 7, 8]),
            Name = index % 5 == 0 ? "Ærlig æble <" + index + ">" : "Row " + index,
            Note = index % 3 == 0 ? null : "note \"" + index + "\"",
            Maybe = index % 4 == 0 ? null : index,
        }),
    ];

    private string SerializedRows() => JsonSerializer.Serialize(_connection.Query<Stored>("select * from #JsonSample order by Id").ToList());

    [Fact]
    public void AQueryIsWrittenToAStreamAsTheRowsSerializeAsObjects()
    {
        _connection.BulkInsert("#JsonSample", Items(50));

        using MemoryStream stream = new();

        using (SqlCommand command = new(Select, _connection))
        using (SqlDataReader reader = command.ExecuteReader())
        {
            Mapper.WriteAll(reader, Json.To(stream));
        }

        Assert.Equal(SerializedRows(), Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AQueryIsStreamedToAStreamAsTheRowsSerializeAsObjects()
    {
        // Enough rows for the writer to send its buffer on more than once.
        _connection.BulkInsert("#JsonSample", Items(3_000));

        using MemoryStream stream = new();

        using (SqlCommand command = new(Select, _connection))
        using (SqlDataReader reader = await command.ExecuteReaderAsync())
        {
            await Mapper.WriteAllAsync(reader, Json.To(stream));
        }

        string text = Encoding.UTF8.GetString(stream.ToArray());

        Assert.True(text.Length > 3 * 16 * 1024);
        Assert.Equal(SerializedRows(), text);
    }

    [Fact]
    public void AnEmptyQueryIsAnEmptyArray()
    {
        using MemoryStream stream = new();

        using (SqlCommand command = new(Select, _connection))
        using (SqlDataReader reader = command.ExecuteReader())
        {
            Mapper.WriteAll(reader, Json.To(stream));
        }

        Assert.Equal("[]", Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public void AJsonArrayIsStreamedIntoABulkInsert()
    {
        List<Item> items = Items(2_000);
        using MemoryStream stream = new(Mapper.WriteAll(items, Json.ToUtf8()));

        Assert.Equal(items.Count, _connection.BulkInsert("#JsonSample", Mapper<Item>.Stream(Json.From(stream))));

        List<Stored> rows = [.. _connection.Query<Stored>("select * from #JsonSample order by Id")];

        Assert.Equal(items.Count, rows.Count);

        for (int index = 0; index < items.Count; index++)
        {
            Assert.Equal(items[index].Big, rows[index].Big);
            Assert.Equal(items[index].Amount, rows[index].Amount);
            Assert.Equal(items[index].Flag, rows[index].Flag);
            Assert.Equal(items[index].Moment, rows[index].Moment);
            Assert.Equal(items[index].Reference, rows[index].Reference);
            Assert.Equal(items[index].Name, rows[index].Name);
            Assert.Equal(items[index].Note, rows[index].Note);
            Assert.Equal(items[index].Maybe, rows[index].Maybe);
        }
    }
}
