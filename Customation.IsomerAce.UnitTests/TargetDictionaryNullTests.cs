namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A null value in a dictionary is a null like any other: the null put under
/// its key, and no scope begun for it. What a dictionary's values are written
/// as is also what is listed when the target cannot write them.
/// </summary>
public sealed class TargetDictionaryNullTests
{
    private sealed class Addr
    {
        public string? City { get; set; }
    }

    private sealed class Holder
    {
        public Dictionary<string, Addr?>? Places { get; set; }

        public Dictionary<string, List<int>?>? Lists { get; set; }
    }

    [Fact]
    public void ANullObjectValueIsTheNullPut()
    {
        Dictionary<string, Addr?> places = new() { ["a"] = new Addr { City = "c" }, ["b"] = null };

        Assert.Equal("""{"a":{"City":"c"},"b":null}""", new JsonTarget().Json(places));
        Assert.Equal("""{"a":{"City":"c"}}""", new JsonTarget(leaves: JsonLeaves.Null).Json(places));
    }

    [Fact]
    public void ANullObjectValueInAMemberIsTheNullPut()
    {
        Holder holder = new() { Places = new() { ["a"] = new Addr { City = "c" }, ["b"] = null } };

        Assert.Equal("""{"Places":{"a":{"City":"c"},"b":null},"Lists":null}""", new JsonTarget().Json(holder));
    }

    [Fact]
    public void ANullDictionaryValueIsTheNullPut()
    {
        Dictionary<string, Dictionary<string, int>?> inner = new() { ["a"] = null, ["b"] = new() { ["x"] = 1 } };

        Assert.Equal("""{"a":null,"b":{"x":1}}""", new JsonTarget().Json(inner));
    }

    [Fact]
    public void ANullArrayValueIsTheNullPut()
    {
        Dictionary<string, string[]?> arrays = new() { ["a"] = null, ["b"] = ["x"] };

        Assert.Equal("""{"a":null,"b":["x"]}""", new JsonTarget().Json(arrays));
    }

    [Fact]
    public void ANullListValueIsTheNullPutAndNoCollectionIsBegun()
    {
        Dictionary<string, List<int>?> lists = new() { ["b"] = null, ["c"] = [1] };

        Assert.Equal("""{"b":null,"c":[1]}""", new JsonTarget().Json(lists));
        Assert.Equal("""{"c":[1]}""", new JsonTarget(leaves: JsonLeaves.Null).Json(lists));
        Assert.Equal("""{"Places":null,"Lists":{"b":null,"c":[1]}}""", new JsonTarget().Json(new Holder { Lists = lists }));
    }

    [Fact]
    public void ANullSequenceValueIsTheNullPut()
    {
        Dictionary<string, IEnumerable<int>?> lists = new() { ["a"] = null };
        Dictionary<string, HashSet<int>?> sets = new() { ["a"] = null };

        Assert.Equal("""{"a":null}""", new JsonTarget().Json(lists));
        Assert.Equal("""{"a":null}""", new JsonTarget().Json(sets));
    }

    [Fact]
    public void ANullValueOfADictionaryDeclaredAsAnObjectIsTheNullPut()
    {
        Dictionary<string, Addr?> places = new() { ["b"] = null };

        Assert.Equal("""{"b":null}""", new JsonTarget().Json<object>(places));
    }

    [Fact]
    public void AValueTheTargetCannotWriteIsLeftOutAndListed()
    {
        JsonTarget target = new(leaves: JsonLeaves.Nested);
        Dictionary<string, Addr?> places = new() { ["a"] = new Addr { City = "c" } };

        Assert.Equal("{}", target.Json(places));
        Assert.Equal(["Addr"], target.Unwritten<Dictionary<string, Addr?>>());
    }

    [Fact]
    public void ACollectionValueTheTargetCannotWriteIsLeftOutAndListed()
    {
        JsonTarget target = new(leaves: JsonLeaves.Collection);
        Dictionary<string, List<int>?> lists = new() { ["a"] = [1] };

        Assert.Equal("{}", target.Json(lists));
        Assert.Equal(["List`1"], target.Unwritten<Dictionary<string, List<int>?>>());
    }

    [Fact]
    public void ADictionaryOfObjectsAndAnythingElseListsNothingWhenItIsWritten()
    {
        Assert.Empty(new JsonTarget().Unwritten<Dictionary<string, Addr?>>());
    }
}
