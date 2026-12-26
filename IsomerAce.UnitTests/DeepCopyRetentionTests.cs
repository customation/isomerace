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
    private static readonly FieldInfo Entries = Table.GetField("_entries", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo Buckets = Table.GetField("_buckets", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo Marks = Table.GetField("_marks", BindingFlags.NonPublic | BindingFlags.Instance)!;

    public sealed class Item
    {
        public string Name = "";
        public List<Item> Children = [];
        public byte[] Payload = new byte[1000];
    }

    /// <summary>Asserts that the table kept on this thread holds nothing: no object, and no bucket or mark that leads to an entry.</summary>
    internal static void AssertTheTableIsEmpty()
    {
        object? spare = Spare.GetValue(null);

        if (spare == null)
        {
            return;
        }

        Assert.Equal(0, (int)Count.GetValue(spare)!);

        Assert.All((int[])Buckets.GetValue(spare)!, bucket => Assert.Equal(0, bucket));
        Assert.All((byte[])Marks.GetValue(spare)!, marks => Assert.Equal(0, marks));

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

    [Fact]
    public void ATableThatHasGrownIsEmptyForTheNextCopyWhateverItsSize()
    {
        // The first copy grows the table; the next ones leave most of it, about a sixteenth of it, or little of it unused.
        foreach (int count in new[] { 3000, 20, 40, 3000, 500, 17, 3000 })
        {
            List<Item> items = [.. Enumerable.Range(0, count).Select(i => new Item { Name = $"{i}", Payload = [] })];
            items.AddRange(items.ToArray());

            List<Item> copy = Mapper<List<Item>>.DeepCopy(items);

            DeepCopyChecker.Check(items, copy);
            Assert.NotNull(Spare.GetValue(null));
            AssertTheTableIsEmpty();
        }
    }

    [Fact]
    public void ATableThatCannotGrowStaysAsItIs()
    {
        // A shift that no hash fits makes the growth fail part of the way, as memory that runs out does.
        FieldInfo[] fields = Table.GetFields(BindingFlags.NonPublic | BindingFlags.Instance);
        object table = Activator.CreateInstance(Table)!;
        Table.GetField("_shift", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(table, 1);
        Count.SetValue(table, 1);
        object entry = ((Array)Entries.GetValue(table)!).GetValue(0)!;
        entry.GetType().GetField("Hash")!.SetValue(entry, uint.MaxValue);
        ((Array)Entries.GetValue(table)!).SetValue(entry, 0);
        object?[] before = [.. fields.Select(field => field.GetValue(table))];

        MethodInfo grow = Table.GetMethod("Grow", BindingFlags.NonPublic | BindingFlags.Instance)!;
        TargetInvocationException error = Assert.Throws<TargetInvocationException>(() => grow.Invoke(table, null));

        Assert.IsType<IndexOutOfRangeException>(error.InnerException);

        for (int i = 0; i < fields.Length; i++)
        {
            object? after = fields[i].GetValue(table);
            Assert.True(fields[i].FieldType.IsValueType ? Equals(before[i], after) : ReferenceEquals(before[i], after), $"{fields[i].Name} is changed");
        }
    }

    /// <summary>An object with a field to follow, so that its copy waits to be completed.</summary>
    public sealed class Holder
    {
        public object? Held;
    }

    [Theory]
    [InlineData(17, 64)]
    [InlineData(100, 64 + 128)]
    [InlineData(1000, 64 + 128 + 256 + 512 + 1024)]
    [InlineData(33_000, (128 * 1024) - 64)]
    public void ATableTakesThirtySevenBytesForEachEntryItHasRoomFor(int count, int room)
    {
        object[] graph = [.. Enumerable.Range(0, count).Select(_ => new Holder())];

        // The first copy compiles; each of the others is made on a thread that keeps no table yet. A table that grows
        // is made anew with twice the room, so the room is that of all sizes it has had.
        Mapper<object[]>.DeepCopy(graph);
        long allocated = long.MaxValue;

        // A garbage collection during a copy makes the thread leave the rest of the block it allocates from, and
        // the count takes that in: the least of several copies is the one that none of that happened to.
        for (int i = 0; i < 8; i++)
        {
            Thread thread = new(() =>
            {
                // The first touch of a thread-static field on a thread makes the thread's storage for such fields, which
                // is as long as the process has given out places before this one. That is not the table: it is made here.
                Assert.Null(Spare.GetValue(null));
                long before = GC.GetAllocatedBytesForCurrentThread();
                Mapper<object[]>.DeepCopy(graph);
                allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            });
            thread.Start();
            thread.Join();
        }

        // The copy itself is an array of references and an object of 24 bytes for each. The rest is the table. Beside
        // its entries it is 56 bytes, and 72 for the headers of its arrays each time it is made: 256 bytes and half a
        // byte for each entry leave room for those, and for a collection in a large copy, but not for a byte an entry more.
        long copy = 24 + (8L * count) + (24L * count);
        Assert.InRange(allocated - copy, 37L * room, (37L * room) + (room / 2) + 256);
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
