using IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>The names a <see cref="QueryParameters"/> holds, for code that writes command text from them.</summary>
public sealed class QueryParameterNamesTests
{
    private sealed class Filter
    {
        public int CustomerId { get; set; }

        public string? Region;

        public int this[int index] => index;

        internal int Hidden { get; set; }

        public int WriteOnly
        {
            set => Hidden = value;
        }
    }

    private record Sums(long First, long Second, long Third);

    [Fact]
    public void AnEmptySetHoldsNoNames()
        => Assert.Empty(new QueryParameters().Names);

    [Fact]
    public void TheMembersOfAnObjectAreNamedInTheirOrder()
        => Assert.Equal(["customerId", "year"], new QueryParameters(new { customerId = 7, year = 2026 }).Names);

    [Fact]
    public void OnlyWhatBecomesAParameterIsNamed()
    {
        IReadOnlyList<string> names = new QueryParameters(new Filter { CustomerId = 7, Region = "north" }).Names;

        Assert.Equal(["CustomerId", "Region"], names.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void TheKeysOfADictionaryAreNamed()
    {
        Dictionary<string, object?> values = new() { ["from"] = 1, ["to"] = null };

        Assert.Equal(["from", "to"], new QueryParameters(values).Names);
    }

    [Fact]
    public void ObjectsComeFirstAndThenWhatWasAddedOneByOne()
    {
        QueryParameters parameters = new QueryParameters()
            .Add("total", dbType: DbType.Decimal, direction: ParameterDirection.Output)
            .AddAll(new { customerId = 7 })
            .Add("result", direction: ParameterDirection.ReturnValue)
            .AddAll(new Dictionary<string, object?> { ["year"] = 2026 });

        Assert.Equal(["customerId", "year", "total", "result"], parameters.Names);
    }

    [Fact]
    public void ANameIsAsItWasGiven()
        => Assert.Equal(["@id", ":name", "plain"], new QueryParameters().Add("@id", 1).Add(":name", "x").Add("plain", 2).Names);

    [Fact]
    public void AReplacedParameterIsNamedOnceWhereItWasAddedLast()
    {
        QueryParameters parameters = new QueryParameters().Add("id", 1).Add("name", "x").Add("@ID", 2);

        Assert.Equal(["name", "@ID"], parameters.Names);
    }

    [Fact]
    public void ACollectionIsOneName()
        => Assert.Equal(["ids"], new QueryParameters().Add("ids", new[] { 1, 2, 3 }).Names);

    [Fact]
    public void ASetInsideASetGivesItsNames()
    {
        QueryParameters inner = new QueryParameters(new { a = 1 }).Add("b", 2);

        Assert.Equal(["a", "b", "c"], new QueryParameters(inner).Add("c", 3).Names);
    }

    [Fact]
    public void TheListIsOfTheMomentItWasAskedFor()
    {
        QueryParameters parameters = new QueryParameters().Add("a", 1);
        IReadOnlyList<string> before = parameters.Names;

        parameters.Add("b", 2);

        Assert.Equal(["a"], before);
        Assert.Equal(["a", "b"], parameters.Names);
    }

    [Fact]
    public void CommandTextWrittenFromTheNamesFindsEveryParameter()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();

        QueryParameters parameters = new QueryParameters(new { first = 1L })
            .Add("second", 20L)
            .AddAll(new Dictionary<string, object?> { ["third"] = 300L });

        // As a call of a function would be written: one argument per name.
        string sql = "select " + string.Join(", ", parameters.Names.Select(name => $"@{name} as {name}"));

        Sums sums = connection.QueryFirst<Sums>(sql, parameters);

        Assert.Equal(new Sums(1, 20, 300), sums);
    }
}
