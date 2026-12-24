using System.Diagnostics;

namespace IsomerAce.UnitTests;

/// <summary>
/// <c>Mapper&lt;T&gt;.DeepCopy</c> of graphs: one copy for each original, cycles kept, graphs of any depth copied
/// without recursion, and generated graphs of random shape checked field by field.
/// </summary>
/// <remarks>Run while no other test class runs: two of the tests measure time.</remarks>
[Collection(DeepCopyGraphs.Name)]
public sealed class DeepCopyGraphTests
{
    public sealed class Node
    {
        public string Name = "";
        public Node? Parent;
        public List<Node> Children = [];
        public Node? Self;
    }

    public sealed class Link
    {
        public int Value;
        public Link? Next;
    }

    public sealed class Tree
    {
        public Tree? Left;
        public Tree? Right;
    }

    public struct Wrapper
    {
        public object? Held;
    }

    /// <summary>A node of a generated graph: references of each kind the copy handles.</summary>
    public sealed class Random1
    {
        public int Id;
        public Random1? One;
        public object? Any;
        public Random1?[]? Array;
        public List<Random1>? List;
        public Dictionary<int, Random1>? ById;
        public HashSet<Random1>? Set;
        public Dictionary<Random1, string>? ByNode;
        public RandomValue Value;
        public object? Boxed;
    }

    public struct RandomValue
    {
        public Random1? Node;
        public int Number;
    }

    /// <summary>A node of a ring: the next node, the first, and one across the ring.</summary>
    public class Ring
    {
        public int Number;
        public Ring? Next;
        public Ring? First;
        public Ring? Across;
    }

    public sealed class LabelledRing : Ring
    {
        public string Label = "";
    }

    /// <summary>How many entries a copy keeps on its stack before it moves them to a table that hashes.</summary>
    private static readonly int OnTheStack = (int)typeof(Mapper).Assembly.GetType("IsomerAce.DeepSmall")!.GetField("Capacity")!.GetRawConstantValue()!;

    [Fact]
    public void SharedReferencesAreSharedInTheCopy()
    {
        Node shared = new() { Name = "shared" };
        Node root = new() { Name = "root", Children = [shared, shared] };
        root.Parent = shared;

        Node copy = Mapper<Node>.DeepCopy(root);

        DeepCopyChecker.Check(root, copy);
        Assert.Same(copy.Children[0], copy.Children[1]);
        Assert.Same(copy.Children[0], copy.Parent);
    }

    [Fact]
    public void ParentsAndChildrenAndSelfReferencesAreCyclesInTheCopy()
    {
        Node root = new() { Name = "root" };
        root.Self = root;

        for (int i = 0; i < 3; i++)
        {
            Node child = new() { Name = $"child{i}", Parent = root };
            child.Children.Add(new Node { Name = "grandchild", Parent = child });
            root.Children.Add(child);
        }

        Node copy = Mapper<Node>.DeepCopy(root);

        DeepCopyChecker.Check(root, copy);
        Assert.Same(copy, copy.Self);
        Assert.Same(copy, copy.Children[1].Parent);
        Assert.Same(copy.Children[2], copy.Children[2].Children[0].Parent);
    }

    [Fact]
    public void CyclesThroughAnArrayADictionaryAndABoxedStruct()
    {
        object[] array = new object[2];
        array[0] = array;
        Dictionary<string, object> dictionary = new() { ["array"] = array };
        array[1] = dictionary;
        object box = new Wrapper();
        typeof(Wrapper).GetField(nameof(Wrapper.Held))!.SetValue(box, box);
        dictionary["box"] = box;

        object[] copy = Mapper<object[]>.DeepCopy(array);

        DeepCopyChecker.Check(array, copy);
        Assert.Same(copy, copy[0]);
        Dictionary<string, object> dictionaryCopy = (Dictionary<string, object>)copy[1];
        Assert.Same(copy, dictionaryCopy["array"]);
        object boxCopy = dictionaryCopy["box"];
        Assert.NotSame(box, boxCopy);
        Assert.Same(boxCopy, ((Wrapper)boxCopy).Held);
    }

    [Fact]
    public void ALinkedListOfAMillionNodesIsCopied()
    {
        LinkedList<int> list = new();

        for (int i = 0; i < 1_000_000; i++)
        {
            list.AddLast(i);
        }

        Stopwatch watch = Stopwatch.StartNew();
        LinkedList<int> copy = Mapper<LinkedList<int>>.DeepCopy(list);
        watch.Stop();

        Assert.Equal(1_000_000, copy.Count);
        Assert.NotSame(list.First, copy.First);
        Assert.Same(copy, copy.Last!.List);
        Assert.Equal(999_999, copy.Last.Value);
        Assert.Same(copy.First, copy.First!.Next!.Previous);
        DeepCopyChecker.Check(list, copy);
        Assert.Equal(1_000_001, DeepCopyChecker.Walked);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }

    [Fact]
    public void AChainOfAMillionObjectsIsCopied()
    {
        Link head = new();
        Link current = head;

        for (int i = 1; i < 1_000_000; i++)
        {
            current = current.Next = new Link { Value = i };
        }

        Link copy = Mapper<Link>.DeepCopy(head);

        int count = 0;
        Link? original = head;

        for (Link? link = copy; link != null; link = link.Next, original = original!.Next)
        {
            Assert.NotSame(original, link);
            Assert.Equal(count++, link.Value);
        }

        Assert.Equal(1_000_000, count);
        DeepCopyChecker.Check(head, copy);
    }

    [Fact]
    public void ATreeAHundredThousandDeepIsCopied()
    {
        Tree root = new();
        Tree current = root;

        for (int i = 0; i < 100_000; i++)
        {
            current.Right = new Tree();
            current.Left = i % 1000 == 0 ? new Tree() : null;
            current = current.Right;
        }

        Tree copy = Mapper<Tree>.DeepCopy(root);

        int depth = 0;

        for (Tree? tree = copy; tree != null; tree = tree.Right)
        {
            depth++;
        }

        Assert.Equal(100_001, depth);
        DeepCopyChecker.Check(root, copy);
    }

    [Fact]
    public void TheTimeIsLinearInTheNumberOfObjects()
    {
        static Link Chain(int length)
        {
            Link head = new();
            Link current = head;

            for (int i = 1; i < length; i++)
            {
                current = current.Next = new Link { Value = i };
            }

            return head;
        }

        static TimeSpan Time(Link head)
        {
            Stopwatch watch = Stopwatch.StartNew();
            Mapper<Link>.DeepCopy(head);
            return watch.Elapsed;
        }

        Link small = Chain(6_250);
        Link large = Chain(800_000);
        TimeSpan smallBest = TimeSpan.MaxValue;
        TimeSpan largeBest = TimeSpan.MaxValue;

        // Taken in turns, so that other work on the machine weighs on both alike.
        for (int run = 0; run < 6; run++)
        {
            TimeSpan smallTime = Time(small);
            TimeSpan largeTime = Time(large);
            smallBest = smallTime < smallBest ? smallTime : smallBest;
            largeBest = largeTime < largeBest ? largeTime : largeBest;
        }

        // 128 times the objects: a quadratic copy would take 16,384 times as long. A linear one takes more than
        // 128 times: a large graph and its table do not fit in the processor's caches, and the collector runs
        // during the large copy and not during the small one. Up to 32 times as long for each object is taken as linear.
        Assert.True(largeBest.Ticks < smallBest.Ticks * 128 * 32, $"{smallBest} for 6,250, {largeBest} for 800,000");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void GraphsAtTheSizeWhereTheTableIsTakenKeepTheirSharingAndCycles(int past) => CheckRing(Math.Max(1, OnTheStack + past));

    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    [InlineData(1025)]
    public void GraphsThatGrowTheTableKeepTheirSharingAndCycles(int count)
        // On a thread of its own, which keeps no table yet: a new one has room for 64 entries, and doubles.
        => OnNewThread(() => CheckRing(count));

    /// <summary>
    /// Copies a ring of exactly this many objects and checks it: the last node points back at the first, and each node
    /// points at the first and at one across the ring, so that references cross from the entries on the stack to those
    /// in the table both ways, and from the entries before the table grew to those after it.
    /// </summary>
    private static void CheckRing(int count)
    {
        Ring[] nodes = [.. Enumerable.Range(0, count).Select(i => i % 3 == 1 ? new LabelledRing { Number = i, Label = $"{i}" } : new Ring { Number = i })];

        for (int i = 0; i < count; i++)
        {
            nodes[i].Next = nodes[(i + 1) % count];
            nodes[i].First = nodes[0];
            nodes[i].Across = nodes[count - 1 - i];
        }

        Ring copy = Mapper<Ring>.DeepCopy(nodes[0]);

        DeepCopyChecker.Check(nodes[0], copy);
        Ring[] copies = new Ring[count];
        Ring at = copy;

        for (int i = 0; i < count; i++, at = at.Next!)
        {
            copies[i] = at;
            Assert.Equal(i, at.Number);
            Assert.Equal(nodes[i].GetType(), at.GetType());
            Assert.DoesNotContain(at, nodes);
        }

        Assert.Same(copy, at);
        Assert.Equal(count, copies.Distinct().Count());

        for (int i = 0; i < count; i++)
        {
            Assert.Same(copy, copies[i].First);
            Assert.Same(copies[count - 1 - i], copies[i].Across);
        }
    }

    /// <summary>An object with nothing to follow, which an array holds many of.</summary>
    public class Leaf
    {
        public int Number;
        public string Name = "";
    }

    public sealed class HoldingLeaf : Leaf
    {
        public Leaf? Held;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(62)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(127)]
    [InlineData(1000)]
    public void LeavesOfAnArrayThatAreSharedAreSharedInTheCopy(int count) => OnNewThread(() =>
    {
        // Each leaf lies in the array twice, the second time after all the others were entered; between them lie nulls
        // and an object of a derived class that holds one of them.
        Leaf[] leaves = [.. Enumerable.Range(0, count).Select(i => new Leaf { Number = i, Name = $"{i}" })];
        HoldingLeaf holding = new() { Number = -1, Held = leaves[count / 2] };
        Leaf?[] array = [.. leaves, null, holding, .. Enumerable.Reverse(leaves), null, holding];
        object[] graph = [array, new List<Leaf?>(array), leaves[0]];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        DeepCopyChecker.Check(graph, copy);
        Leaf?[] copied = (Leaf?[])copy[0];
        Assert.Equal(count + 1, copied.OfType<Leaf>().Distinct().Count());
        Assert.Same(copied[0], copy[2]);
        Assert.Same(copied[count / 2], ((HoldingLeaf)copied[count + 1]!).Held);

        for (int i = 0; i < count; i++)
        {
            Assert.Equal(i, copied[i]!.Number);
            Assert.Same(copied[i], copied[(2 * count) + 1 - i]);
        }
    });

    [Fact]
    public void ObjectsWaitingWhenADictionaryTakesTheTableAreCompleted() => OnNewThread(() =>
    {
        // A dictionary whose keys are copied is filled at the end, which takes the table before 16 objects are met:
        // the nodes entered before and after it are completed from there.
        Node before = new() { Name = "before" };
        Node after = new() { Name = "after", Parent = before };
        before.Children.Add(after);
        after.Self = after;
        object[] graph = [before, new Dictionary<Node, Node> { [before] = after }, after, new Node { Name = "last", Parent = after }];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        DeepCopyChecker.Check(graph, copy);
        Dictionary<Node, Node> dictionary = (Dictionary<Node, Node>)copy[1];
        Assert.Same(copy[2], dictionary[(Node)copy[0]]);
        Assert.Same(copy[2], ((Node)copy[3]).Parent);
    });

    /// <summary>Runs a check on a thread of its own, where no table is kept from another copy.</summary>
    private static void OnNewThread(Action check)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                check();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.Start();
        thread.Join();
        Assert.True(failure is null, $"{failure}");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void GeneratedGraphsAreCopiedExactly(int seed)
    {
        Random random = new(seed);

        for (int graph = 0; graph < 100; graph++)
        {
            Random1 root = Generate(random, random.Next(1, 60));

            Random1 copy = Mapper<Random1>.DeepCopy(root);

            DeepCopyChecker.Check(root, copy);
        }
    }

    /// <summary>A graph of <paramref name="count"/> nodes, linked at random by every kind of reference, with cycles and sharing.</summary>
    private static Random1 Generate(Random random, int count)
    {
        Random1[] nodes = new Random1[count];

        for (int i = 0; i < count; i++)
        {
            nodes[i] = new Random1 { Id = i };
        }

        Random1 Pick() => nodes[random.Next(count)];
        Random1? Maybe() => random.Next(4) == 0 ? null : Pick();

        foreach (Random1 node in nodes)
        {
            node.One = Maybe();
            node.Value = new RandomValue { Node = Maybe(), Number = random.Next() };

            switch (random.Next(6))
            {
                case 0:
                    node.Any = Pick();
                    break;
                case 1:
                    node.Any = new RandomValue { Node = Pick() };
                    break;
                case 2:
                    node.Any = random.Next();
                    break;
                case 3:
                    node.Any = nodes[random.Next(count)].Array;
                    break;
                case 4:
                    node.Any = $"text{random.Next(10)}";
                    break;
            }

            if (random.Next(3) == 0)
            {
                node.Array = [.. Enumerable.Range(0, random.Next(5)).Select(_ => Maybe())];
            }

            if (random.Next(3) == 0)
            {
                node.List = [.. Enumerable.Range(0, random.Next(5)).Select(_ => Pick())];
            }

            if (random.Next(4) == 0)
            {
                node.ById = [];

                for (int i = random.Next(5); i > 0; i--)
                {
                    node.ById[random.Next(100)] = Pick();
                }
            }

            if (random.Next(4) == 0)
            {
                node.Set = [];
                node.ByNode = [];

                for (int i = random.Next(5); i > 0; i--)
                {
                    Random1 picked = Pick();
                    node.Set.Add(picked);
                    node.ByNode[picked] = $"n{i}";
                }
            }

            if (random.Next(5) == 0)
            {
                node.Boxed = new RandomValue { Node = Pick(), Number = 1 };
            }
        }

        // Shares a list, an array, a dictionary and a box between some of the nodes.
        for (int i = 0; i < count / 4; i++)
        {
            Random1 from = Pick();
            Random1 to = Pick();
            to.List ??= from.List;
            to.Array ??= from.Array;
            to.ById ??= from.ById;
            to.Boxed ??= from.Boxed;
        }

        return nodes[0];
    }
}

/// <summary>The collection of <see cref="DeepCopyGraphTests"/>: it does not run beside the others.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DeepCopyGraphs
{
    internal const string Name = "DeepCopyGraphs";
}
