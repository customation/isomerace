using System.Runtime.CompilerServices;

namespace IsomerAce;

/// <summary>
/// One deep copy in progress: the table of what has been copied, which is also the list of copies
/// still to complete. A copy runs on that list, never on the call stack, so a graph of any depth is
/// copied in time linear in the number of its objects.
/// </summary>
/// <remarks>
/// <para>
/// Copying a reference looks the original up by identity; an object not met before gets its shell
/// (a clone whose fields still point at originals, an empty dictionary) and an entry, and nothing is
/// followed then. The loop takes the entries in the order they were added and completes each by its
/// plan, which copies the references the shell holds in the same way. Dictionaries and sets whose keys
/// or comparer are copies are filled when the loop is done, so that the keys are complete when they are
/// hashed; the last noted is filled first, so that a collection reached through the keys of another is
/// filled before that other one.
/// </para>
/// <para>
/// The copier lives on the stack of the call that copies, and is passed on by reference. Its first
/// <see cref="DeepSmall.Capacity"/> entries are on that stack too, looked up by comparing references
/// one by one: a small graph is copied without hashing an object and without writing to a table on the
/// heap, which a long-lived table would make the collector track. A graph with more objects moves its
/// entries to a <see cref="DeepTable"/>, which hashes; a copy that has dictionaries or sets to fill at
/// the end uses one too. One table is kept per thread for reuse: a copy takes it out of the thread's slot
/// while it runs, so that a copy made by code the copy calls (a registered function, a key's hash code)
/// has a table of its own, and clears it when it ends, also when it fails.
/// </para>
/// </remarks>
internal struct DeepCopier
{
    [ThreadStatic]
    private static DeepTable? _spare;

    private DeepSmall _small;
    private DeepTable? _table;
    private int _count;
    private DeepRegistry _registry;

    /// <summary>The copy of a value that is not null, made by the registrations in force when the call starts.</summary>
    public static object Run(object root)
    {
        DeepRegistry registry = DeepRegistry.Current;
        Type type = root.GetType();
        DeepPlan? plan = registry.Roots.First;

        if (plan == null || plan.Type != type)
        {
            plan = registry.Roots.Find(type, registry);
        }

        if (plan.Passes)
        {
            return root;
        }

        // The entries on the stack start empty.
        DeepCopier copier = new() { _small = default, _registry = registry };

        try
        {
            object copy = copier.CopyOf(root, plan);
            copier.Complete();
            return copy;
        }
        finally
        {
            if (copier._table is { } table && table.Clear())
            {
                _spare = table;
            }
        }
    }

    /// <summary>The copy of an object whose plan is known and does not pass it on: found, or a shell made at that point.</summary>
    public object CopyOf(object original, DeepPlan plan) => Found(original, out int hash) ?? Add(original, hash, plan);

    /// <summary>The copy of an object of any class, whose plan is found through the slot's cache.</summary>
    public object CopyAny(object original, DeepSite site)
    {
        Type type = original.GetType();
        DeepPlan? plan = site.First;

        if (plan == null || plan.Type != type)
        {
            plan = site.Find(type, _registry);
        }

        return plan.Passes ? original : CopyOf(original, plan);
    }

    /// <summary>
    /// The copy of an original met before, or null. <paramref name="hash"/> is what <see cref="Enter"/> takes
    /// for it if nothing is entered in between: its hash code where the table is in use.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? Found(object original, out int hash)
    {
        if (_table == null)
        {
            hash = 0;
            int found = _small.Find(original, _count);
            return found >= 0 ? _small.Copies[found] : null;
        }

        return _table.Find(original, out hash);
    }

    /// <summary>
    /// Enters the copy of an original not met before, with the plan that completes it (null for none);
    /// <paramref name="hash"/> is the one <see cref="Found"/> gave, with nothing entered since.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Enter(object original, object copy, DeepPlan? plan, int hash)
    {
        int count = _count;

        if (_table == null && count < DeepSmall.Capacity)
        {
            // The entries on the stack start empty, and a plan of null is not written.
            _small.Originals[count] = original;
            _small.Copies[count] = copy;

            if (plan != null)
            {
                _small.Plans[count] = plan;
            }

            _count = count + 1;
        }
        else
        {
            EnterInTable(original, copy, plan, hash);
        }
    }

    /// <summary>Enters a copy in the table, which is taken if it is not in use yet.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void EnterInTable(object original, object copy, DeepPlan? plan, int hash)
    {
        if (_table is { } table)
        {
            table.Add(original, copy, plan, hash);
        }
        else
        {
            Table().Add(original, copy, plan, RuntimeHelpers.GetHashCode(original));
        }

        _count++;
    }

    /// <summary>Notes a dictionary or set to fill when every copy is complete.</summary>
    public void Defer(DeepFill fill) => Table().Fills.Add(fill);

    /// <summary>Makes the shell of an object not met before and enters it; <paramref name="hash"/> is the one <see cref="Found"/> gave.</summary>
    private object Add(object original, int hash, DeepPlan plan)
    {
        DeepTable? before = _table;

        // The shell may copy other objects first (a dictionary's comparer), and so move the entries to the table.
        object copy = plan.Shell(original, ref this);

        if (before == null && _table != null)
        {
            hash = RuntimeHelpers.GetHashCode(original);
        }

        Enter(original, copy, ReferenceEquals(copy, original) || plan.Completion == null ? null : plan, hash);
        return copy;
    }

    /// <summary>The table on the heap, taken from the thread's slot and given the entries made so far the first time it is needed.</summary>
    private DeepTable Table()
    {
        if (_table != null)
        {
            return _table;
        }

        DeepTable table = _spare ?? new DeepTable();
        _spare = null;
        _table = table;

        for (int i = 0; i < _count; i++)
        {
            object original = _small.Originals[i]!;
            table.Add(original, _small.Copies[i]!, _small.Plans[i], RuntimeHelpers.GetHashCode(original));
        }

        return table;
    }

    /// <summary>
    /// Completes the entries in order, those added meanwhile too, then fills what waited for complete keys.
    /// </summary>
    private void Complete()
    {
        int i = 0;

        // The entries may move to the table while a copy completes: then the loop goes on there.
        for (; i < _count && _table == null; i++)
        {
            if (_small.Plans[i] is { } plan)
            {
                plan.Completion!(_small.Originals[i]!, _small.Copies[i]!, ref this);
            }
        }

        if (_table is { } table)
        {
            for (; i < _count; i++)
            {
                // The table may grow while a copy completes, so nothing is held by reference across the call.
                ref DeepTable.Entry entry = ref table.Entries[i];

                if (entry.Plan is { } plan)
                {
                    object original = entry.Original;
                    object copy = entry.Copy;
                    plan.Completion!(original, copy, ref this);
                }
            }

            table.Fill();
        }
    }
}

/// <summary>
/// The first entries of a copy, which lie on the stack of the call: originals, their copies, and the plans
/// that complete them (null for none). On .NET Standard there are none, and every copy uses a <see cref="DeepTable"/>.
/// </summary>
internal struct DeepSmall
{
#if NET8_0_OR_GREATER
    /// <summary>
    /// How many entries lie on the stack. Looking an object up compares it with each, which costs less than
    /// hashing it up to about this many; past it, the table on the heap hashes.
    /// </summary>
    public const int Capacity = 16;

    /// <summary>The originals.</summary>
    public DeepObjects Originals;

    /// <summary>Their copies.</summary>
    public DeepObjects Copies;

    /// <summary>The plans that complete them (null for none).</summary>
    public DeepPlans Plans;

    /// <summary>The index of an original among the first <paramref name="count"/>, or -1.</summary>
    public readonly int Find(object original, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (ReferenceEquals(Originals[i], original))
            {
                return i;
            }
        }

        return -1;
    }
#else
    /// <summary>How many entries lie on the stack: none.</summary>
    public const int Capacity = 0;

    /// <summary>The originals: none.</summary>
    public readonly DeepObjects Originals => default;

    /// <summary>The copies: none.</summary>
    public readonly DeepObjects Copies => default;

    /// <summary>The plans: none.</summary>
    public readonly DeepPlans Plans => default;

    /// <summary>The index of an original among the first <paramref name="count"/>: never found.</summary>
    public readonly int Find(object original, int count) => -1;
#endif
}

#if NET8_0_OR_GREATER
/// <summary>Objects of the entries on the stack.</summary>
[InlineArray(DeepSmall.Capacity)]
internal struct DeepObjects
{
    private object? _first;
}

/// <summary>Plans of the entries on the stack.</summary>
[InlineArray(DeepSmall.Capacity)]
internal struct DeepPlans
{
    private DeepPlan? _first;
}
#else
/// <summary>No entries on the stack: <see cref="DeepSmall.Capacity"/> is 0, and nothing reads or writes one.</summary>
internal struct DeepObjects
{
    public readonly ref object? this[int index] => throw new IndexOutOfRangeException();
}

/// <summary>No entries on the stack: <see cref="DeepSmall.Capacity"/> is 0, and nothing reads or writes one.</summary>
internal struct DeepPlans
{
    public readonly ref DeepPlan? this[int index] => throw new IndexOutOfRangeException();
}
#endif

/// <summary>
/// The entries of a copy past those on the stack, hashed by identity (<see cref="RuntimeHelpers.GetHashCode(object)"/>),
/// in the order they were added, and the dictionaries and sets to fill at the end. Kept per thread for reuse;
/// one that grew past <see cref="Keep"/> entries is dropped.
/// </summary>
internal sealed class DeepTable
{
    /// <summary>Keep a table for reuse, but not the storage of an unusually large graph.</summary>
    private const int Keep = 32 * 1024;

    /// <summary>The entries in the order they were added; the array is replaced as the table grows.</summary>
    public Entry[] Entries = new Entry[64];
    private int[] _buckets = new int[128];
    private int _mask = 127;
    private int _count;
    private List<DeepFill>? _fills;

    /// <summary>An original, its copy, the plan that completes the copy (null for none), and the chain of its bucket.</summary>
    internal struct Entry
    {
        public object Original;
        public object Copy;
        public DeepPlan? Plan;
        public int Hash;
        public int Next;
    }

    /// <summary>The dictionaries and sets to fill when every copy is complete.</summary>
    public List<DeepFill> Fills => _fills ??= [];

    /// <summary>The copy of an original entered before, or null; <paramref name="hash"/> is its hash code either way.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? Find(object original, out int hash)
    {
        hash = RuntimeHelpers.GetHashCode(original);
        Entry[] entries = Entries;

        for (int index = _buckets[hash & _mask] - 1; index >= 0; index = entries[index].Next)
        {
            if (ReferenceEquals(entries[index].Original, original))
            {
                return entries[index].Copy;
            }
        }

        return null;
    }

    /// <summary>Enters an original that is not in the table.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(object original, object copy, DeepPlan? plan, int hash)
    {
        if (_count == Entries.Length)
        {
            Grow();
        }

        int bucket = hash & _mask;
        ref Entry entry = ref Entries[_count];
        entry.Original = original;
        entry.Copy = copy;

        // A cleared or new entry has no plan: null is not written.
        if (plan != null)
        {
            entry.Plan = plan;
        }

        entry.Hash = hash;
        entry.Next = _buckets[bucket] - 1;
        _buckets[bucket] = ++_count;
    }

    /// <summary>Fills what waited for complete keys: the last noted first, since a collection reached through the keys of another is completed, and noted, after it.</summary>
    public void Fill()
    {
        if (_fills != null)
        {
            for (int i = _fills.Count - 1; i >= 0; i--)
            {
                _fills[i].Fill();
            }
        }
    }

    /// <summary>Forgets the copy; false when the table is too large to keep.</summary>
    public bool Clear()
    {
        if (_fills != null)
        {
            if (_fills.Count > Keep)
            {
                _fills = null;
            }
            else
            {
                _fills.Clear();
            }
        }

        if (_count > Keep)
        {
            return false;
        }

        if (_count > _buckets.Length / 8)
        {
            // Many entries: one pass over the buckets costs less than finding each entry's.
            _buckets.AsSpan().Clear();
        }
        else
        {
            for (int i = 0; i < _count; i++)
            {
                _buckets[Entries[i].Hash & _mask] = 0;
            }
        }

        Entries.AsSpan(0, _count).Clear();
        _count = 0;
        return true;
    }

    private void Grow()
    {
        Entry[] entries = new Entry[Entries.Length * 2];
        Array.Copy(Entries, entries, _count);
        int[] buckets = new int[entries.Length * 2];
        int mask = buckets.Length - 1;

        for (int i = 0; i < _count; i++)
        {
            int bucket = entries[i].Hash & mask;
            entries[i].Next = buckets[bucket] - 1;
            buckets[bucket] = i + 1;
        }

        Entries = entries;
        _buckets = buckets;
        _mask = mask;
    }
}

/// <summary>
/// A slot whose objects can be of more than one class (a field of a class that is not sealed, of an
/// interface, of <see cref="object"/>, an array): the plans of the classes it has held, so that the
/// class of an object is compared, not looked up.
/// </summary>
internal sealed class DeepSite
{
    private const int Most = 8;

    private DeepPlan[] _more = [];

    /// <summary>The plan of the first class the slot held.</summary>
    public DeepPlan? First;

    /// <summary>The plan for a class the slot holds, found in the cache or made by the registry.</summary>
    public DeepPlan Find(Type type, DeepRegistry registry)
    {
        DeepPlan[] more = _more;

        foreach (DeepPlan known in more)
        {
            if (known.Type == type)
            {
                return known;
            }
        }

        DeepPlan plan = registry.PlanFor(type);

        if (First == null)
        {
            First = plan;
        }
        else if (more.Length < Most)
        {
            _more = [.. more, plan];
        }

        return plan;
    }
}

/// <summary>A dictionary or set that is filled when every copy is complete.</summary>
internal abstract class DeepFill
{
    public abstract void Fill();
}


