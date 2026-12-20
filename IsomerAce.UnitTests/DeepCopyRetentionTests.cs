using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace IsomerAce.UnitTests;

/// <summary>
/// <c>Mapper&lt;T&gt;.DeepCopy</c> keeps nothing of a graph after it returns or fails, is safe on many threads while
/// registrations change, and a copy made by code that a copy calls is a copy of its own.
/// </summary>
public sealed class DeepCopyRetentionTests
{
    private static readonly Type Copier = typeof(Mapper).Assembly.GetType("IsomerAce.DeepCopier")!;
    private static readonly Type Table = typeof(Mapper).Assembly.GetType("IsomerAce.DeepTable")!;
    private static readonly FieldInfo Spare = Copier.GetField("_spare", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly FieldInfo Count = Table.GetField("_count", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo Entries = Table.GetField("Entries", BindingFlags.Public | BindingFlags.Instance)!;

    public sealed class Item
    {
        public string Name = "";
        public List<Item> Children = [];
        public byte[] Payload = new byte[1000];
    }

    /// <summary>Asserts that the table kept on this thread holds nothing.</summary>
    internal static void AssertTheTableIsEmpty()
    {
        object? spare = Spare.GetValue(null);

        if (spare == null)
        {
            return;
        }

        Assert.Equal(0, (int)Count.GetValue(spare)!);

        foreach (object? entry in (IEnumerable)Entries.GetValue(spare)!)
        {
            foreach (FieldInfo field in entry!.GetType().GetFields())
            {
                Assert.True(field.FieldType.IsValueType || field.GetValue(entry) == null, $"The table holds a {field.Name}");
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Original, WeakReference Copy) CopyAndForget()
    {
        Item item = new() { Name = "root" };
        item.Children.Add(new Item { Name = "child" });
        item.Children.Add(item);
        Item copy = Mapper<Item>.DeepCopy(item);
        return (new WeakReference(item), new WeakReference(copy));
    }

    /// <summary>Copied by a function that fails.</summary>
    public sealed class Exploding;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference FailAndForget()
    {
        Item item = new() { Name = "root" };
        item.Children.Add(new Item { Name = "child" });
        object[] graph = [item, new Exploding()];
        Assert.Throws<InvalidOperationException>(() => Mapper<object[]>.DeepCopy(graph));
        return new WeakReference(item);
    }

    [Fact]
    public void NothingOfAGraphIsKeptAfterACopy()
    {
        (WeakReference original, WeakReference copy) = CopyAndForget();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(original.IsAlive);
        Assert.False(copy.IsAlive);
        AssertTheTableIsEmpty();
    }

    [Fact]
    public void NothingOfAGraphIsKeptAfterAFailure()
    {
        Mapper.CopyWith<Exploding>(_ => throw new InvalidOperationException("exploded"));
        WeakReference original = FailAndForget();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(original.IsAlive);
        AssertTheTableIsEmpty();
        Assert.Equal("next", Mapper<Item>.DeepCopy(new Item { Name = "next" }).Name);
    }

    [Fact]
    public void ALargeTableIsNotKept()
    {
        List<Item> items = [.. Enumerable.Range(0, 40_000).Select(i => new Item { Name = $"{i}", Payload = [] })];

        List<Item> copy = Mapper<List<Item>>.DeepCopy(items);

        Assert.Equal(40_000, copy.Count);
        Assert.Null(Spare.GetValue(null));

        // A graph of more objects than a copy keeps on its stack takes a table of its own size, which is kept, empty.
        List<Item> next = [.. Enumerable.Range(0, 40).Select(i => new Item { Name = $"{i}", Payload = [] })];
        Assert.Equal(40, Mapper<List<Item>>.DeepCopy(next).Count);
        Assert.NotNull(Spare.GetValue(null));
        AssertTheTableIsEmpty();
    }

    /// <summary>A key whose hash code makes a copy of its own while the outer copy fills a set.</summary>
    public sealed class Reentrant
    {
        public List<int> Values = [1, 2];
        public int Seen;

        public override int GetHashCode()
        {
            List<int> inner = Mapper<List<int>>.DeepCopy(Values);
            Seen = inner.Count;
            return inner.Sum();
        }

        public override bool Equals(object? obj) => obj is Reentrant other && other.Values.SequenceEqual(Values);
    }

    [Fact]
    public void ACopyMadeWhileASetIsFilledIsACopyOfItsOwn()
    {
        Reentrant key = new();
        HashSet<Reentrant> set = [key];
        (HashSet<Reentrant> Set, List<int> Values) graph = (set, key.Values);

        var copy = Mapper<(HashSet<Reentrant> Set, List<int> Values)>.DeepCopy(graph);

        Reentrant copiedKey = copy.Set.Single();
        Assert.Same(copy.Values, copiedKey.Values);
        Assert.NotSame(key.Values, copy.Values);
        Assert.Equal(2, copiedKey.Seen);
        Assert.Contains(copiedKey, copy.Set);
    }

    public sealed class Flipping
    {
        public int Marker;
    }

    public sealed class ThreadGraph
    {
        public Flipping? Flipping;
        public List<ThreadGraph> Children = [];
        public Dictionary<string, ThreadGraph> ByName = [];
        public ThreadGraph? Parent;
    }

    public sealed class OtherGraph
    {
        public object?[] Things = [];
    }

    [Fact]
    public void CopiesOnManyThreadsWhileRegistrationsChangeAreRight()
    {
        ThreadGraph root = new() { Flipping = new Flipping { Marker = 1 } };

        for (int i = 0; i < 20; i++)
        {
            ThreadGraph child = new() { Parent = root, Flipping = root.Flipping };
            root.Children.Add(child);
            root.ByName[$"c{i}"] = child;
        }

        OtherGraph other = new() { Things = [root, "text", 3, new List<int> { 1 }, root.Children] };
        using CancellationTokenSource stop = new();
        List<Exception> failures = [];
        Mapper.ShareOnCopy<Flipping>();

        Thread registering = new(() =>
        {
            for (int i = 0; !stop.IsCancellationRequested; i++)
            {
                Thread.Sleep(1);

                if (i % 2 == 0)
                {
                    Mapper.ShareOnCopy<Flipping>();
                }
                else
                {
                    Mapper.CopyWith<Flipping>(flipping => new Flipping { Marker = flipping.Marker + 1 });
                }
            }
        });

        Thread[] copying = [.. Enumerable.Range(0, 8).Select(t => new Thread(() =>
        {
            try
            {
                for (int i = 0; i < 300; i++)
                {
                    ThreadGraph copy = t % 2 == 0 ? Mapper<ThreadGraph>.DeepCopy(root) : (ThreadGraph)Mapper<OtherGraph>.DeepCopy(other).Things[0]!;
                    Flipping flipping = copy.Flipping!;
                    Assert.True(ReferenceEquals(flipping, root.Flipping) || flipping.Marker == 2);
                    Assert.All(copy.Children, child => Assert.Same(flipping, child.Flipping));
                    Assert.All(copy.Children, child => Assert.Same(copy, child.Parent));
                    Assert.Same(copy.Children[3], copy.ByName["c3"]);
                    Assert.NotSame(root.Children[3], copy.Children[3]);
                }
            }
            catch (Exception error)
            {
                lock (failures)
                {
                    failures.Add(error);
                }
            }
        }))];

        registering.Start();

        foreach (Thread thread in copying)
        {
            thread.Start();
        }

        foreach (Thread thread in copying)
        {
            thread.Join();
        }

        stop.Cancel();
        registering.Join();
        Assert.Empty(failures);
    }
}
