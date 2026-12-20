using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace IsomerAce.UnitTests;

/// <summary>
/// <c>Mapper&lt;T&gt;.DeepCopy</c> of collections: <see cref="Dictionary{TKey, TValue}"/> and <see cref="HashSet{T}"/>
/// built anew with the copies of their keys, every other collection copied field by field.
/// </summary>
public sealed class DeepCopyCollectionTests
{
    public sealed class Item(string name)
    {
        public string Name = name;
        public List<Item> Others = [];
    }

    /// <summary>A key compared by its content.</summary>
    public sealed class Code(string value) : IEquatable<Code>
    {
        public string Value = value;
        public List<int> Parts = [];

        public bool Equals(Code? other) => other != null && other.Value == Value && other.Parts.SequenceEqual(Parts);

        public override bool Equals(object? obj) => Equals(obj as Code);

        public override int GetHashCode() => Value.GetHashCode() ^ Parts.Count;
    }

    /// <summary>A key that refers back to the dictionary it is a key of.</summary>
    public sealed class Owned(string name) : IEquatable<Owned>
    {
        public string Name = name;
        public Dictionary<Owned, int>? Owner;

        public bool Equals(Owned? other) => other != null && other.Name == Name && ReferenceEquals(other.Owner, Owner);

        public override bool Equals(object? obj) => Equals(obj as Owned);

        public override int GetHashCode() => Name.GetHashCode();
    }

    /// <summary>A comparer of its own, with state.</summary>
    public sealed class LengthComparer(int unit) : IEqualityComparer<string>
    {
        public int Unit = unit;

        public bool Equals(string? x, string? y) => x?.Length / Unit == y?.Length / Unit;

        public int GetHashCode(string text) => text.Length / Unit;
    }

    /// <summary>A comparer whose hash codes depend on the identity of an object it holds, which is copied with it.</summary>
    public sealed class SaltedComparer : IEqualityComparer<string>
    {
        public object Salt = new();

        public bool Equals(string? x, string? y) => x == y;

        public int GetHashCode(string text) => text.GetHashCode() ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Salt);
    }

    /// <summary>A comparer whose hash codes are read from a dictionary it holds, with values that are copied.</summary>
    public sealed class RankComparer : IEqualityComparer<string>
    {
        public Dictionary<string, object> Ranks = [];

        public bool Equals(string? x, string? y) => x == y;

        public int GetHashCode(string text) => ((List<int>)Ranks[text]).Count;
    }

    /// <summary>A key whose hash code is the number of entries of a dictionary it holds, whose keys are copied.</summary>
    public sealed class Counted
    {
        public Dictionary<Item, int> Inner = [];

        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        public override int GetHashCode() => Inner.Count;
    }

    public sealed class Views
    {
        public Memory<int> First;
        public Memory<int> Second;
        public ReadOnlyMemory<int> Third;
        public ArraySegment<int> Segment;
        public ArraySegment<int> OtherSegment;
    }

    public sealed class Query
    {
        public List<int> Numbers = [1, 2, 3, 4];
        public IEnumerable<int>? Even;
        public IEnumerable<string>? Texts;
    }

    [Fact]
    public void ListsQueuesStacksAndLinkedListsAreCopiedFieldByField()
    {
        Item shared = new("shared");
        List<Item> list = [shared, new("a"), shared];
        Queue<Item> queue = new([shared, new("q")]);
        queue.Dequeue();
        queue.Enqueue(shared);
        Stack<Item> stack = new([new("s"), shared]);
        LinkedList<Item> linked = new([shared, new("l"), shared]);
        object[] all = [list, queue, stack, linked];

        object[] copy = Mapper<object[]>.DeepCopy(all);

        DeepCopyChecker.Check(all, copy);
        List<Item> listCopy = (List<Item>)copy[0];
        Assert.Same(listCopy[0], listCopy[2]);
        Assert.Same(listCopy[0], ((Queue<Item>)copy[1]).Last());
        Assert.Same(listCopy[0], ((Stack<Item>)copy[2]).Peek());
        Assert.Same(listCopy[0], ((LinkedList<Item>)copy[3]).Last!.Value);
        listCopy.Add(new Item("more"));
        Assert.Equal(3, list.Count);
        ((LinkedList<Item>)copy[3]).AddFirst(new Item("first"));
        Assert.Equal(3, linked.Count);
    }

    [Fact]
    public void SortedCollectionsConcurrentDictionariesAndImmutableCollectionsAreCopied()
    {
        Item shared = new("shared");
        SortedDictionary<string, Item> sorted = new() { ["b"] = shared, ["a"] = new Item("a") };
        SortedSet<int> sortedSet = [3, 1, 2];
        ConcurrentDictionary<string, Item> concurrent = new() { ["x"] = shared, ["y"] = new Item("y") };
        ImmutableList<Item> immutableList = ImmutableList.Create(shared, new Item("i"));
        ImmutableDictionary<string, Item> immutableDictionary = ImmutableDictionary<string, Item>.Empty.Add("k", shared);
        object[] all = [sorted, sortedSet, concurrent, immutableList, immutableDictionary];

        object[] copy = Mapper<object[]>.DeepCopy(all);

        DeepCopyChecker.Check(all, copy);
        SortedDictionary<string, Item> sortedCopy = (SortedDictionary<string, Item>)copy[0];
        Assert.Equal(["a", "b"], sortedCopy.Keys);
        Assert.Same(sortedCopy["b"], ((ConcurrentDictionary<string, Item>)copy[2])["x"]);
        Assert.Same(sortedCopy["b"], ((ImmutableList<Item>)copy[3])[0]);
        Assert.Same(sortedCopy["b"], ((ImmutableDictionary<string, Item>)copy[4])["k"]);
        Assert.True(((SortedSet<int>)copy[1]).SetEquals([1, 2, 3]));
        ((ConcurrentDictionary<string, Item>)copy[2])["z"] = new Item("z");
        Assert.False(concurrent.ContainsKey("z"));
        sortedCopy.Remove("a");
        Assert.Equal(2, sorted.Count);
    }

    [Fact]
    public void ADictionaryWithStringKeysKeepsItsOrder()
    {
        Dictionary<string, Item> dictionary = [];

        for (int i = 0; i < 20; i++)
        {
            dictionary[$"k{i}"] = new Item($"v{i}");
        }

        dictionary.Remove("k3");
        dictionary.Remove("k11");
        dictionary["late"] = dictionary["k5"];

        Dictionary<string, Item> copy = Mapper<Dictionary<string, Item>>.DeepCopy(dictionary);

        DeepCopyChecker.Check(dictionary, copy);
        Assert.Equal(dictionary.Keys, copy.Keys);
        Assert.Same(copy["k5"], copy["late"]);
        copy.Add("new", new Item("new"));
        Assert.False(dictionary.ContainsKey("new"));
    }

    [Fact]
    public void KeysComparedByReferenceAreFoundInTheCopy()
    {
        Item first = new("first");
        Item second = new("second");
        Dictionary<Item, string> dictionary = new() { [first] = "1", [second] = "2" };
        HashSet<Item> set = [first, second];
        (Dictionary<Item, string> Dictionary, HashSet<Item> Set, Item First) graph = (dictionary, set, first);

        var copy = Mapper<(Dictionary<Item, string> Dictionary, HashSet<Item> Set, Item First)>.DeepCopy(graph);

        DeepCopyChecker.Check(graph, copy);
        Assert.Equal("1", copy.Dictionary[copy.First]);
        Assert.Contains(copy.First, copy.Set);
        Assert.False(copy.Dictionary.ContainsKey(first));
        Assert.DoesNotContain(first, copy.Set);
    }

    [Fact]
    public void KeysHashedByTheirContentAreHashedWhenTheyAreComplete()
    {
        Code code = new("c");
        code.Parts.AddRange([1, 2, 3]);
        Dictionary<Code, Item> dictionary = new() { [code] = new Item("v") };
        HashSet<Code> set = [code, new Code("d")];
        object[] graph = [dictionary, set];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        DeepCopyChecker.Check(graph, copy);
        Code copied = ((Dictionary<Code, Item>)copy[0]).Keys.Single();
        Assert.Same(copied, ((HashSet<Code>)copy[1]).First());
        Assert.True(((Dictionary<Code, Item>)copy[0]).ContainsKey(copied));
        Assert.Contains(copied, (HashSet<Code>)copy[1]);
        Assert.Equal(set.Select(item => item.Value), ((HashSet<Code>)copy[1]).Select(item => item.Value));
    }

    [Fact]
    public void ADictionaryKeepsItsComparer()
    {
        Dictionary<string, int> ignoringCase = new(StringComparer.OrdinalIgnoreCase) { ["Key"] = 1 };
        LengthComparer lengths = new(1);
        Dictionary<string, int> byLength = new(lengths) { ["abc"] = 3 };
        HashSet<string> setByLength = new(lengths) { "abcd" };
        object[] graph = [ignoringCase, byLength, setByLength];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        DeepCopyChecker.Check(graph, copy);
        Assert.Same(StringComparer.OrdinalIgnoreCase, ((Dictionary<string, int>)copy[0]).Comparer);
        Assert.Equal(1, ((Dictionary<string, int>)copy[0])["KEY"]);
        IEqualityComparer<string> comparer = ((Dictionary<string, int>)copy[1]).Comparer;
        Assert.IsType<LengthComparer>(comparer);
        Assert.NotSame(lengths, comparer);
        Assert.Same(comparer, ((HashSet<string>)copy[2]).Comparer);
        Assert.Equal(3, ((Dictionary<string, int>)copy[1])["xyz"]);
    }

    [Fact]
    public void AComparerThatIsCopiedIsCompleteWhenTheKeysAreHashed()
    {
        SaltedComparer salted = new();
        Dictionary<string, int> dictionary = new(salted) { ["a"] = 1, ["b"] = 2 };
        HashSet<string> set = new(salted) { "a", "b" };
        object[] graph = [dictionary, set];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        Dictionary<string, int> dictionaryCopy = (Dictionary<string, int>)copy[0];
        HashSet<string> setCopy = (HashSet<string>)copy[1];
        Assert.NotSame(salted, dictionaryCopy.Comparer);
        Assert.Same(dictionaryCopy.Comparer, setCopy.Comparer);
        Assert.NotSame(salted.Salt, ((SaltedComparer)dictionaryCopy.Comparer).Salt);
        Assert.True(dictionaryCopy.ContainsKey("a"));
        Assert.Equal(2, dictionaryCopy["b"]);
        Assert.Contains("a", setCopy);
        Assert.Contains("b", setCopy);
        Assert.Equal(["a", "b"], dictionaryCopy.Keys);
        Assert.Equal(["a", "b"], setCopy);
    }

    [Fact]
    public void AComparerThatReadsADictionaryOfItsOwnFindsItComplete()
    {
        RankComparer rank = new();
        rank.Ranks["a"] = new List<int> { 1 };
        rank.Ranks["b"] = new List<int> { 1, 2 };
        Dictionary<string, List<int>> dictionary = new(rank) { ["a"] = [10], ["b"] = [20] };
        HashSet<string> set = new(rank) { "b", "a" };
        object[] graph = [dictionary, set];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        Dictionary<string, List<int>> dictionaryCopy = (Dictionary<string, List<int>>)copy[0];
        HashSet<string> setCopy = (HashSet<string>)copy[1];
        Assert.NotSame(rank, dictionaryCopy.Comparer);
        Assert.Equal([20], dictionaryCopy["b"]);
        Assert.NotSame(dictionary["b"], dictionaryCopy["b"]);
        Assert.Contains("a", setCopy);
        Assert.Equal(["b", "a"], setCopy);
    }

    [Fact]
    public void AKeyThatHashesAnotherCollectionWhoseKeysAreCopiedFindsItFilled()
    {
        Counted counted = new();
        counted.Inner[new Item("x")] = 1;
        counted.Inner[new Item("y")] = 2;
        Dictionary<Counted, string> dictionary = new() { [counted] = "c" };
        HashSet<Counted> set = [counted];
        object[] graph = [dictionary, set];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        Dictionary<Counted, string> dictionaryCopy = (Dictionary<Counted, string>)copy[0];
        Counted countedCopy = dictionaryCopy.Keys.Single();
        Assert.NotSame(counted, countedCopy);
        Assert.Equal(2, countedCopy.Inner.Count);
        Assert.Equal("c", dictionaryCopy[countedCopy]);
        Assert.Contains(countedCopy, (HashSet<Counted>)copy[1]);
    }

    [Fact]
    public void AKeyThatRefersBackToItsDictionaryIsFound()
    {
        Dictionary<Owned, int> dictionary = [];
        Owned key = new("k") { Owner = dictionary };
        dictionary[key] = 1;

        Dictionary<Owned, int> copy = Mapper<Dictionary<Owned, int>>.DeepCopy(dictionary);

        DeepCopyChecker.Check(dictionary, copy);
        Owned copiedKey = copy.Keys.Single();
        Assert.Same(copy, copiedKey.Owner);
        Assert.Equal(1, copy[copiedKey]);
    }

    [Fact]
    public void ADictionaryCanBeAValueInItself()
    {
        Dictionary<string, object> dictionary = [];
        dictionary["self"] = dictionary;
        dictionary["number"] = 1;

        Dictionary<string, object> copy = Mapper<Dictionary<string, object>>.DeepCopy(dictionary);

        DeepCopyChecker.Check(dictionary, copy);
        Assert.Same(copy, copy["self"]);
    }

    [Fact]
    public void ADictionaryWithStructKeysAndValuesWithReferences()
    {
        Item shared = new("s");
        Dictionary<(string, Item), (Item, int)> dictionary = new() { [("a", shared)] = (shared, 1), [("b", new Item("b"))] = (shared, 2) };
        HashSet<KeyValuePair<int, Item>> set = [new(1, shared)];
        object[] graph = [dictionary, set];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        DeepCopyChecker.Check(graph, copy);
        var dictionaryCopy = (Dictionary<(string, Item), (Item, int)>)copy[0];
        (string, Item) firstKey = dictionaryCopy.Keys.First();
        Assert.Same(firstKey.Item2, dictionaryCopy[firstKey].Item1);
        Assert.Same(firstKey.Item2, ((HashSet<KeyValuePair<int, Item>>)copy[1]).Single().Value);
    }

    [Fact]
    public void AClassDerivedFromDictionaryIsCopiedFieldByField()
    {
        Derived derived = new() { ["a"] = new Item("a") };
        derived.Extra = derived["a"];

        Derived copy = Mapper<Derived>.DeepCopy(derived);

        DeepCopyChecker.Check(derived, copy);
        Assert.Same(copy["a"], copy.Extra);
    }

    public sealed class Derived : Dictionary<string, Item>
    {
        public Item? Extra;
    }

    [Fact]
    public void TwoViewsOfOneArrayAreViewsOfOneCopiedArray()
    {
        int[] numbers = [1, 2, 3, 4, 5];
        Views views = new()
        {
            First = numbers.AsMemory(0, 2),
            Second = numbers.AsMemory(2),
            Third = numbers,
            Segment = new ArraySegment<int>(numbers, 1, 3),
            OtherSegment = new ArraySegment<int>(numbers),
        };

        Views copy = Mapper<Views>.DeepCopy(views);

        DeepCopyChecker.Check(views, copy);
        copy.First.Span[0] = 100;
        Assert.Equal(1, numbers[0]);
        Assert.Equal(100, copy.Third.Span[0]);
        Assert.Equal(100, copy.OtherSegment.Array![0]);
        Assert.Same(copy.Segment.Array, copy.OtherSegment.Array);
        Assert.Equal([3, 4, 5], copy.Second.ToArray());
    }

    [Fact]
    public void AMemoryStreamIsCopiedWithItsBytes()
    {
        MemoryStream stream = new();
        stream.Write([1, 2, 3], 0, 3);

        MemoryStream copy = Mapper<MemoryStream>.DeepCopy(stream);

        Assert.Equal(3, copy.Position);
        copy.WriteByte(4);
        Assert.Equal([1, 2, 3, 4], copy.ToArray());
        Assert.Equal([1, 2, 3], stream.ToArray());
    }

    [Fact]
    public void AQueryHeldInAFieldEnumeratesTheCopiedList()
    {
        Query query = new();
        query.Even = query.Numbers.Where(number => number % 2 == 0);
        query.Texts = query.Numbers.Select(number => number.ToString());

        Query copy = Mapper<Query>.DeepCopy(query);

        copy.Numbers.Add(6);
        Assert.Equal([2, 4, 6], copy.Even!);
        Assert.Equal(["1", "2", "3", "4", "6"], copy.Texts!);
        Assert.Equal([2, 4], query.Even);
    }
}
