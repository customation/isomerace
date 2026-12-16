using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Data;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A real provider. SQLite stores only integers, reals, text and blobs, so
/// most members here are filled through a conversion.
/// </summary>
public sealed class SqliteTests : IDisposable
{
    public enum Kind
    {
        Book = 1,
        Tool = 2,
    }

    private class Item
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public decimal Price { get; set; }
        public double Weight { get; set; }
        public bool InStock { get; set; }
        public DateTime Added { get; set; }
#if NET8_0_OR_GREATER
        public DateOnly? Discontinued { get; set; }
#endif
        public Guid Reference { get; set; }
        public Kind Kind { get; set; }
        public Kind? SecondKind { get; set; }
        public byte[]? Image { get; set; }
        public short? Shelf { get; set; }
    }

    private record ItemSummary(long Id, string Name, int NameLength);

    private static readonly Guid Reference = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public SqliteTests()
    {
        _connection.Open();
        Execute("""
            create table Item (
                Id integer primary key, Name text, Price text, Weight real, InStock integer,
                Added text, Discontinued text, Reference text, Kind integer, SecondKind text,
                Image blob, Shelf integer)
            """);
        Execute($"""
            insert into Item values
                (1, 'Anvil', '149.90', 22.5, 1, '2011-09-08 13:01:56', '2026-12-15', '{Reference}', 2, 'book', x'0102', 4),
                (2, null, '0', 0, 0, '2026-12-15 00:00:00', null, '{Guid.Empty}', 1, null, null, null)
            """);
    }

    public void Dispose() => _connection.Dispose();

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private List<T> Query<T>(string sql, CommandBehavior behavior = CommandBehavior.Default)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        using SqliteDataReader reader = command.ExecuteReader(behavior);
        return Mapper<T>.MapAll(reader);
    }

    [Theory]
    [InlineData(CommandBehavior.Default)]
    [InlineData(CommandBehavior.SequentialAccess)]
    public void MapsObjects(CommandBehavior behavior)
    {
        List<Item> items = Query<Item>("select * from Item order by Id", behavior);

        Assert.Equal(2, items.Count);

        Item anvil = items[0];
        Assert.Equal(1, anvil.Id);
        Assert.Equal("Anvil", anvil.Name);
        Assert.Equal(149.90m, anvil.Price);
        Assert.Equal(22.5, anvil.Weight);
        Assert.True(anvil.InStock);
        Assert.Equal(new DateTime(2011, 9, 8, 13, 1, 56), anvil.Added);
#if NET8_0_OR_GREATER
        Assert.Equal(new DateOnly(2026, 12, 15), anvil.Discontinued);
#endif
        Assert.Equal(Reference, anvil.Reference);
        Assert.Equal(Kind.Tool, anvil.Kind);
        Assert.Equal(Kind.Book, anvil.SecondKind);
        Assert.Equal([1, 2], anvil.Image!);
        Assert.Equal((short)4, anvil.Shelf);

        Item second = items[1];
        Assert.Equal(2, second.Id);
        Assert.Null(second.Name);
        Assert.Equal(0m, second.Price);
        Assert.False(second.InStock);
#if NET8_0_OR_GREATER
        Assert.Null(second.Discontinued);
#endif
        Assert.Equal(Guid.Empty, second.Reference);
        Assert.Equal(Kind.Book, second.Kind);
        Assert.Null(second.SecondKind);
        Assert.Null(second.Image);
        Assert.Null(second.Shelf);
    }

    [Fact]
    public void MapsRecordsFromExpressions()
    {
        List<ItemSummary> summaries = Query<ItemSummary>(
            "select Id, coalesce(Name, '?') as Name, length(Name) as name_length from Item order by Id");

        Assert.Equal([new ItemSummary(1, "Anvil", 5), new ItemSummary(2, "?", 0)], summaries);
    }

    [Fact]
    public void ReadsSingleValues()
    {
        Assert.Equal([2], Query<int>("select count(*) from Item"));
        Assert.Equal([1L, 2L], Query<long>("select Id from Item order by Id"));
        Assert.Equal(["Anvil", null], Query<string?>("select Name from Item order by Id"));
        Assert.Equal([149.90m, 0m], Query<decimal>("select Price from Item order by Id"));
        Assert.Equal([Kind.Tool, Kind.Book], Query<Kind>("select Kind from Item order by Id"));
        Assert.Equal([4, null], Query<int?>("select Shelf from Item order by Id"));
        Assert.Equal([null], Query<int?>("select max(Shelf) from Item where Id > 5"));
        Assert.Equal([Reference], Query<Guid>("select Reference from Item where Id = 1"));
    }

    [Fact]
    public void AnEmptyResultGivesAnEmptyList()
    {
        Assert.Empty(Query<Item>("select * from Item where Id > 5"));
    }

    [Fact]
    public void AValueThatDoesNotFitIsAnError()
    {
        DataException exception = Assert.Throws<DataException>(() => Query<Item>("select 'heavy' as Weight"));

        Assert.Contains("Column 'Weight'", exception.Message);
        Assert.Contains("Item.Weight", exception.Message);
    }
}
