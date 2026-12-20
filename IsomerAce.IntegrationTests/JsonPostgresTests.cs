using IsomerAce.Data;
using Npgsql;
using System.Text;
using System.Text.Json;

namespace IsomerAce.IntegrationTests;

using Json = IsomerAce.Json.Json;

/// <summary>
/// JSON on PostgreSQL: a query written straight to a stream, and a JSON
/// array streamed into a bulk insert. Needs a server: the connection string
/// comes from the environment variable ISOMERACE_POSTGRES, and defaults as in
/// <see cref="PostgresTests"/>. The table is temporary.
/// </summary>
public sealed class JsonPostgresTests : IDisposable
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
        Environment.GetEnvironmentVariable("ISOMERACE_POSTGRES")
        ?? "Host=localhost;Database=isomerace;Username=isomerace;Password=isomerace";

    /// <summary>The columns under the names the objects have, in the order they have them: the JSON of the rows then reads as that of the objects.</summary>
    private const string Select = """
        select id as "Id", big as "Big", amount as "Amount", flag as "Flag", moment as "Moment",
            reference as "Reference", name as "Name", note as "Note", maybe as "Maybe"
        from json_sample order by id
        """;

    private readonly NpgsqlConnection _connection = new(ConnectionString);

    public JsonPostgresTests()
    {
        _connection.Open();
        _connection.Execute("""
            create temp table json_sample (
                id serial primary key, big bigint, amount numeric(18, 4), flag boolean, moment timestamp,
                reference uuid, name text, note text, maybe integer);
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

    private string SerializedRows() => JsonSerializer.Serialize(_connection.Query<Stored>("select * from json_sample order by id").ToList());

    [Fact]
    public void AQueryIsWrittenToAStreamAsTheRowsSerializeAsObjects()
    {
        _connection.BulkInsert("json_sample", Items(50));

        using MemoryStream stream = new();

        using (NpgsqlCommand command = new(Select, _connection))
        using (NpgsqlDataReader reader = command.ExecuteReader())
        {
            Mapper.WriteAll(reader, Json.To(stream));
        }

        Assert.Equal(SerializedRows(), Encoding.UTF8.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task AQueryIsStreamedToAStreamAsTheRowsSerializeAsObjects()
    {
        // Enough rows for the writer to send its buffer on more than once.
        _connection.BulkInsert("json_sample", Items(3_000));

        using MemoryStream stream = new();

        using (NpgsqlCommand command = new(Select, _connection))
        using (NpgsqlDataReader reader = await command.ExecuteReaderAsync())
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

        using (NpgsqlCommand command = new(Select, _connection))
        using (NpgsqlDataReader reader = command.ExecuteReader())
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

        Assert.Equal(items.Count, _connection.BulkInsert("json_sample", Mapper<Item>.Stream(Json.From(stream))));

        List<Stored> rows = [.. _connection.Query<Stored>("select * from json_sample order by id")];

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
