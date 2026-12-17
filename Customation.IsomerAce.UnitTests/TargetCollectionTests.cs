namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Sequences, dictionaries and values declared as <c>object</c>: what a target
/// writes for each, as members and as items.
/// </summary>
public sealed class TargetCollectionTests
{
    private sealed class Lists
    {
        public List<int> Numbers { get; set; } = [];

        public int[] Array { get; set; } = [];

        public IEnumerable<string?> Texts { get; set; } = [];

        public HashSet<int> Set { get; set; } = [];

        public List<List<int>> Rows { get; set; } = [];

        public List<Item> Items { get; set; } = [];
    }

    private sealed class Item
    {
        public int A { get; set; }
    }

    private static Lists Sample() => new()
    {
        Numbers = [1, 2],
        Array = [3],
        Texts = ["a", null, "b"],
        Set = [4],
        Rows = [[1], [2, 3]],
        Items = [new Item { A = 1 }, new Item { A = 2 }],
    };

    [Fact]
    public void ASequenceUnderANameIsACollectionOfItsElements()
    {
        Assert.Equal(
            "{\"Numbers\":[1,2],\"Array\":[3],\"Texts\":[\"a\",null,\"b\"],\"Set\":[4],\"Rows\":[[1],[2,3]],\"Items\":[{\"A\":1},{\"A\":2}]}",
            new JsonTarget().Json(Sample()));
    }

    [Fact]
    public void ANullSequenceIsMissing()
    {
        Assert.Equal("{\"Numbers\":null,\"Array\":[],\"Texts\":[],\"Set\":[],\"Rows\":[],\"Items\":[]}",
            new JsonTarget().Json(new Lists { Numbers = null! }));
    }

    [Fact]
    public void ASequenceWithoutACollectionIsLeftOutAndListed()
    {
        JsonTarget target = new(leaves: JsonLeaves.Collection);

        Assert.Equal("{}", target.Json(Sample()));
        Assert.Equal(["Lists.Numbers", "Lists.Array", "Lists.Texts", "Lists.Set", "Lists.Rows", "Lists.Items"], target.Unwritten<Lists>());
        Assert.Empty(target.Names<Lists>());
    }

    [Fact]
    public void ASequenceGivenToWriteIsACollectionWithoutAName()
    {
        JsonTarget target = new();

        Assert.Equal("[1,2]", target.Json(new List<int> { 1, 2 }));
        Assert.Equal("[1,2]", target.Json(new[] { 1, 2 }));
        Assert.Equal("[\"a\",null]", target.Json(new List<string?> { "a", null }));
        Assert.Equal("[[1],[2]]", target.Json(new List<int[]> { new[] { 1 }, new[] { 2 } }));
        Assert.Equal("[]", target.Json(new List<Item>()));
    }

    [Fact]
    public void SetsAndArraysOfTextAndObjectsAreCollectionsToo()
    {
        JsonTarget target = new();

        Assert.Equal("[\"a\",null]", target.Json(new HashSet<string?> { "a", null }));
        Assert.Equal("[null,\"b\"]", target.Json(new string?[] { null, "b" }));
        Assert.Equal("[{\"A\":1},null]", target.Json(new Item?[] { new() { A = 1 }, null }));
        Assert.Equal("[{\"A\":1}]", target.Json<IEnumerable<object>>(new object[] { new Item { A = 1 } }));
        Assert.Equal("[{\"X\":1,\"Y\":2}]", target.Json(new List<TargetObjectTests.Point> { new() { X = 1, Y = 2 } }));
    }

    private readonly struct Three : IEnumerable<int>
    {
        public IEnumerator<int> GetEnumerator()
        {
            yield return 1;
            yield return 2;
            yield return 3;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void ASequenceThatIsAStructIsACollectionToo()
    {
        Assert.Equal("[1,2,3]", new JsonTarget().Json(new Three()));
    }

    [Fact]
    public void ABytesArrayIsACollectionOfNumbers()
    {
        Assert.Equal("[1,2]", new JsonTarget().Json(new byte[] { 1, 2 }));
    }

    [Fact]
    public void WriteAllWritesTheItemsOfASequenceAsACollectionWithoutAName()
    {
        JsonTarget target = new();

        Assert.Equal("[{\"A\":1},{\"A\":2}]", target.JsonAll(new List<Item> { new() { A = 1 }, new() { A = 2 } }));
        Assert.Equal("[1,2,3]", target.JsonAll(Enumerable.Range(1, 3)));
        Assert.Equal("[1,2]", target.JsonAll<IEnumerable<int>>(new[] { 1, 2 }));
    }

    [Fact]
    public void WriteAllRefusesAnItem()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new JsonTarget().JsonAll(new Item()));

        Assert.Equal("A Item is one item. Use Write.", error.Message);
    }

    [Fact]
    public void WriteAllRefusesNothing()
    {
        Assert.Throws<ArgumentNullException>(() => new JsonTarget().JsonAll<List<int>>(null!));
    }

    [Fact]
    public void WithoutItemsNothingIsWrittenAroundTheElements()
    {
        Assert.Equal("int 1;int 2;", new ChosenTarget("int").Text(new List<int> { 1, 2 }));
    }

    [Fact]
    public void ANullElementWithoutANullElementPutIsLeftOut()
    {
        JsonTarget target = new(leaves: JsonLeaves.NullElement);

        Assert.Equal("[\"a\",\"b\"]", target.Json(new List<string?> { "a", null, "b" }));
    }

    private sealed class Holder
    {
        public object? Value { get; set; }
    }

    private sealed class Inner
    {
        public int A { get; set; }
    }

    [Fact]
    public void AnObjectHoldingAnIntIsWrittenAsAnInt()
    {
        Assert.Equal("{\"Value\":5}", new JsonTarget().Json(new Holder { Value = 5 }));
    }

    [Fact]
    public void AnObjectHoldingAStringIsWrittenAsAString()
    {
        Assert.Equal("{\"Value\":\"x\"}", new JsonTarget().Json(new Holder { Value = "x" }));
    }

    [Fact]
    public void AnObjectHoldingANumberOfAnotherTypeIsWrittenByTheRulesForThatType()
    {
        Assert.Equal("{\"Value\":7}", new JsonTarget().Json(new Holder { Value = (short)7 }));
        Assert.Equal("{\"Value\":\"" + new Guid("00000000-0000-0000-0000-000000000002") + "\"}",
            new JsonTarget().Json(new Holder { Value = new Guid("00000000-0000-0000-0000-000000000002") }));
    }

    [Fact]
    public void AnObjectHoldingAnObjectIsWrittenAsThatObjectUnderTheName()
    {
        Assert.Equal("{\"Value\":{\"A\":1}}", new JsonTarget().Json(new Holder { Value = new Inner { A = 1 } }));
    }

    [Fact]
    public void AnObjectHoldingAnObjectWithoutNestedIsLeftOut()
    {
        Assert.Equal("{}", new JsonTarget(leaves: JsonLeaves.Nested).Json(new Holder { Value = new Inner { A = 1 } }));
    }

    [Fact]
    public void AnObjectHoldingAListIsACollection()
    {
        Assert.Equal("{\"Value\":[1,2]}", new JsonTarget().Json(new Holder { Value = new List<int> { 1, 2 } }));
    }

    [Fact]
    public void AnObjectHoldingADictionaryIsAnObjectOfItsEntries()
    {
        Assert.Equal("{\"Value\":{\"a\":1}}", new JsonTarget().Json(new Holder { Value = new Dictionary<string, int> { ["a"] = 1 } }));
    }

    [Fact]
    public void ADbNullIsNullAndSoIsNull()
    {
        JsonTarget target = new();

        Assert.Equal("{\"Value\":null}", target.Json(new Holder { Value = DBNull.Value }));
        Assert.Equal("{\"Value\":null}", target.Json(new Holder()));
    }

    [Fact]
    public void ElementsDeclaredAsObjectAreWrittenAsTheClassesTheyAre()
    {
        Assert.Equal("[1,\"x\",{\"A\":2},null,[true]]",
            new JsonTarget().Json(new List<object?> { 1, "x", new Inner { A = 2 }, null, new List<bool> { true } }));
    }

    [Fact]
    public void TheMethodForAClassMetAtRunTimeIsMadeOnce()
    {
        JsonTarget target = new();
        string first = target.Json(new Holder { Value = new Inner { A = 1 } });
        string second = target.Json(new Holder { Value = new Inner { A = 2 } });

        Assert.Equal("{\"Value\":{\"A\":1}}", first);
        Assert.Equal("{\"Value\":{\"A\":2}}", second);
    }

    private sealed class Bag
    {
        public Dictionary<string, int> Counts { get; set; } = [];

        public Dictionary<string, object?> Things { get; set; } = [];
    }

    [Fact]
    public void ADictionaryMemberIsAnObjectOfItsEntriesWithTheKeysAsNames()
    {
        Bag bag = new()
        {
            Counts = new Dictionary<string, int> { ["Alpha"] = 1, ["Beta"] = 2 },
            Things = new Dictionary<string, object?> { ["N"] = 5, ["S"] = "x", ["Z"] = null },
        };

        Assert.Equal(
            "{\"Counts\":{\"Alpha\":1,\"Beta\":2},\"Things\":{\"N\":5,\"S\":\"x\",\"Z\":null}}",
            new JsonTarget().Json(bag));
        Assert.Equal(
            "{\"counts\":{\"alpha\":1,\"beta\":2},\"things\":{\"n\":5,\"s\":\"x\",\"z\":null}}",
            new JsonTarget(camel: true).Json(bag));
    }

    [Fact]
    public void ADictionaryGivenToWriteIsAnItem()
    {
        JsonTarget target = new();

        Assert.Equal("{\"a\":1,\"b\":2}", target.Json(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }));
        Assert.Equal("{\"a\":1,\"b\":\"x\",\"c\":null}",
            target.Json(new Dictionary<string, object?> { ["a"] = 1, ["b"] = "x", ["c"] = null }));
        Assert.Equal("{\"a\":1}", target.Json<IReadOnlyDictionary<string, int>>(new Dictionary<string, int> { ["a"] = 1 }));
    }

    [Fact]
    public void ADictionaryWithoutNestedIsLeftOutAsAMember()
    {
        JsonTarget target = new(leaves: JsonLeaves.Nested);

        Assert.Equal("{}", target.Json(new Bag { Counts = new Dictionary<string, int> { ["a"] = 1 } }));
        Assert.Equal(["Bag.Counts", "Bag.Things"], target.Unwritten<Bag>());
    }

    [Fact]
    public void ADictionaryOfCollectionsWritesEachValueAsACollectionUnderItsKey()
    {
        Assert.Equal("{\"a\":[1,2],\"b\":[]}",
            new JsonTarget().Json(new Dictionary<string, List<int>> { ["a"] = [1, 2], ["b"] = [] }));
    }

    [Fact]
    public void ADictionaryOfObjectsWritesEachValueUnderItsKey()
    {
        Assert.Equal("{\"x\":{\"A\":1},\"y\":{\"A\":2}}",
            new JsonTarget().Json(new Dictionary<string, Inner> { ["x"] = new() { A = 1 }, ["y"] = new() { A = 2 } }));
    }

    [Fact]
    public void TheNameFunctionRunsOncePerDistinctKey()
    {
        int calls = 0;
        CountingTarget target = new(() => calls++);

        target.Text(new Dictionary<string, int> { ["k"] = 1 });
        int afterFirst = calls;
        target.Text(new Dictionary<string, int> { ["k"] = 2 });
        target.Text(new Dictionary<string, int> { ["k"] = 3 });

        Assert.Equal(afterFirst, calls);
    }

    private sealed class CountingTarget : Target<System.Text.StringBuilder, string>
    {
        public CountingTarget(Action counted)
            : base(name =>
            {
                counted();
                return name;
            })
        {
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
            Item(writer => writer.Append('{'), writer => writer.Append('}'));
        }

        public string Text<T>(T item)
        {
            System.Text.StringBuilder writer = new();
            Write(item, writer);
            return writer.ToString();
        }
    }

    [Fact]
    public void ADictionaryTargetWritesValuesAsObjects()
    {
        Dictionary<string, object?> made = (Dictionary<string, object?>)new DictionaryTarget().Made(Sample())!;

        Assert.Equal([1, 2], (List<object?>)made["Numbers"]!);
        Assert.Equal(["a", null, "b"], (List<object?>)made["Texts"]!);
        Assert.Equal(2, ((List<object?>)made["Items"]!).Count);
        Assert.Equal(2, ((Dictionary<string, object?>)((List<object?>)made["Items"]!)[1]!)["A"]);
    }

    [Fact]
    public void ADictionaryTargetGivesObjectsHeldAsObjectsToThePutForObject()
    {
        Inner inner = new() { A = 1 };

        Dictionary<string, object?> made = (Dictionary<string, object?>)new DictionaryTarget().Made(new Holder { Value = inner })!;

        Assert.Same(inner, made["Value"]);
    }

    [Fact]
    public void ACollectionThatDoesNotSayWhatItHoldsIsWrittenAsACollectionOfObjects()
    {
        System.Collections.ArrayList list = new() { 1, "a" };
        JsonTarget target = new();

        Assert.Equal("""[1,"a"]""", target.Json(list));
        Assert.Equal(target.JsonAll(list), target.Json(list));
        Assert.Equal("""{"L":[1,"a"]}""", target.Json(new { L = list }));
    }

    [Fact]
    public void ANonGenericTableOfEntriesIsWrittenAsItsEntries()
    {
        System.Collections.Hashtable table = new() { ["a"] = 1 };
        JsonTarget target = new();

        Assert.Equal("""[{"Key":"a","Value":1}]""", target.Json(table));
        Assert.Equal(target.JsonAll(table), target.Json(table));
    }
}
