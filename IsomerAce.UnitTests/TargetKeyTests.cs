using System.Collections.Concurrent;
using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// The keys of a dictionary written as an object are data: they are named by
/// the key function, and only they. What the engine derives from code and
/// schema (members, flattened members, columns, the names of a source of one's
/// own) is named by the name function.
/// </summary>
public sealed class TargetKeyTests
{
    private sealed class Counts
    {
        public int Total { get; set; }

        public Dictionary<string, int>? ByDay { get; set; }
    }

    private sealed class Line
    {
        public int Quantity { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public Dictionary<string, Line>? Lines { get; set; }

        public Dictionary<string, Dictionary<string, int>>? Grid { get; set; }

        public Dictionary<string, object?>? Anything { get; set; }
    }

    private static ProbeTarget Keyed() => new(new ProbeOptions { Key = key => "K:" + key });

    [Fact]
    public void ADictionaryItemIsNamedByKeyAndNotByName()
    {
        Dictionary<string, int> counts = new() { ["a"] = 1, ["b"] = 2 };

        Assert.Equal("{K:a:int=1;K:b:int=2;}", Keyed().Text(counts));
    }

    [Fact]
    public void WithoutAKeyFunctionKeysAreNamedByTheNameFunction()
    {
        Dictionary<string, int> counts = new() { ["a"] = 1 };

        Assert.Equal("{N:a:int=1;}", new ProbeTarget().Text(counts));
    }

    [Fact]
    public void AMemberIsNamedByNameAndItsDictionaryKeysByKey()
    {
        Counts counts = new() { Total = 3, ByDay = new() { ["mon"] = 1, ["tue"] = 2 } };

        Assert.Equal("{N:Total:int=3;N:ByDay{K:mon:int=1;K:tue:int=2;}}", Keyed().Text(counts));
    }

    [Fact]
    public void EveryShapeOfDictionaryIsNamedByKey()
    {
        ProbeTarget target = Keyed();
        SortedDictionary<string, int> sorted = new() { ["a"] = 1 };
        ConcurrentDictionary<string, int> concurrent = new() { ["b"] = 2 };
        IDictionary<string, int> interfaced = new Dictionary<string, int> { ["c"] = 3 };
        IReadOnlyDictionary<string, int> readOnly = new Dictionary<string, int> { ["d"] = 4 };

        Assert.Equal("{K:a:int=1;}", target.Text(sorted));
        Assert.Equal("{K:b:int=2;}", target.Text(concurrent));
        Assert.Equal("{K:c:int=3;}", target.Text(interfaced));
        Assert.Equal("{K:d:int=4;}", target.Text(readOnly));
    }

    [Fact]
    public void DictionariesInsideDictionariesAreNamedByKeyAtEveryLevel()
    {
        Dictionary<string, Dictionary<string, int>> grid = new() { ["r1"] = new() { ["c1"] = 1 }, ["r2"] = new() { ["c2"] = 2 } };

        Assert.Equal("{K:r1{K:c1:int=1;}K:r2{K:c2:int=2;}}", Keyed().Text(grid));
    }

    [Fact]
    public void TheMembersOfAnObjectInADictionaryAreNamedByName()
    {
        Order order = new()
        {
            Id = 7,
            Lines = new() { ["first"] = new Line { Quantity = 2 } },
            Grid = new() { ["g"] = new() { ["h"] = 5 } },
            Anything = new() { ["x"] = new Line { Quantity = 9 }, ["y"] = "text", ["z"] = null },
        };

        Assert.Equal(
            "{N:Id:int=7;N:Lines{K:first{N:Quantity:int=2;}}N:Grid{K:g{K:h:int=5;}}N:Anything{K:x{N:Quantity:int=9;}K:y:string=text;K:z:null;}}",
            Keyed().Text(order));
    }

    [Fact]
    public void ADictionaryHeldAsAnObjectIsNamedByKey()
    {
        ProbeTarget target = Keyed();
        object counts = new Dictionary<string, int> { ["a"] = 1 };

        Assert.Equal("{K:a:int=1;}", target.Text(counts));
    }

    [Fact]
    public void ADictionaryInACollectionIsNamedByKey()
    {
        List<Dictionary<string, int>> list = [new() { ["a"] = 1 }, new() { ["b"] = 2 }];

        Assert.Equal("[{K:a:int=1;}{K:b:int=2;}]", Keyed().TextOfAll(list));
    }

    [Fact]
    public void TheColumnsOfATableAreNamedByNameAndNotByKey()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(5);

        Assert.Equal("[{N:Id:int=5;}]", Keyed().TextOfAll(table));
        Assert.Equal("[{N:Id:int=5;}]", Keyed().TextOfAll(table.CreateDataReader()));
    }

    [Fact]
    public void NamesAreNamedByNameAlone()
    {
        ProbeTarget target = Keyed();

        Assert.Equal(["Id", "Lines", "Grid", "Anything"], target.Names<Order>());
    }

    [Fact]
    public void ThePlainTargetRunsTheKeyFunctionOnceForEachDistinctKey()
    {
        PlainTarget target = new(withKey: true);
        Dictionary<string, int> counts = new() { ["a"] = 1, ["b"] = 2 };

        target.Text(counts);
        target.Text(counts);
        target.Text(counts);

        Assert.Equal(2, target.KeyCalls.Count);
        Assert.Equal(0, target.NameCalls.Count);
    }

    [Fact]
    public void TheKeysKeptAreBoundedAndTheRestIsNamedForEachWrite()
    {
        PlainTarget target = new(withKey: true);
        Dictionary<string, int> many = Enumerable.Range(0, 1100).ToDictionary(number => "k" + number, number => number);

        target.Text(many);

        Assert.Equal(1100, target.KeyCalls.Count);

        target.Text(many);

        // The 1,024 first are kept; each of the other 76 is named again.
        Assert.Equal(1100 + 76, target.KeyCalls.Count);
        Assert.Equal(0, target.NameCalls.Count);
    }

    [Fact]
    public void ADictionaryWrittenWithoutAKeyFunctionIsBoundedByTheNameFunction()
    {
        PlainTarget target = new();
        Dictionary<string, int> many = Enumerable.Range(0, 1100).ToDictionary(number => "k" + number, number => number);

        target.Text(many);
        target.Text(many);

        Assert.Equal(1100 + 76, target.NameCalls.Count);
        Assert.Equal(0, target.KeyCalls.Count);
    }

    [Fact]
    public void ANullNameFunctionIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => new NullNamed());
    }

    private sealed class NullNamed : Target<System.Text.StringBuilder, string>
    {
        public NullNamed()
            : base(null!)
        {
        }
    }
}
