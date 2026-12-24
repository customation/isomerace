using System.Diagnostics.CodeAnalysis;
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
/// followed then. The loop takes the entries that have something to follow in the order they were added
/// and completes each by its plan, which copies the references the shell holds in the same way. Dictionaries and sets whose keys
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
    private int _next;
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
    public object CopyOf(object original, DeepPlan plan)
    {
        if (_table is not { } table)
        {
            return CopyFromStack(original, plan);
        }

        return table.Find(original, out uint hash) ?? AddToTable(original, plan, hash);
    }

    /// <summary>Enters an object that is not in the table, whose hash is known, and makes its shell.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private object AddToTable(object original, DeepPlan plan, uint hash)
    {
        if (plan.ShellFirst)
        {
            return EnterShell(original, plan);
        }

        ref object? copy = ref _table!.Add(original, plan.Completion == null ? null : plan, hash);
        return copy = plan.Shell(original, ref this);
    }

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

    /// <summary><see cref="CopyOf"/> while the entries lie on the stack.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private object CopyFromStack(object original, DeepPlan plan)
    {
        if (plan.ShellFirst)
        {
            int found = _small.Find(original, _count);
            return found >= 0 ? _small.Copies[found]! : EnterShell(original, plan);
        }

        ref object? copy = ref Enter(original, plan.Completion == null ? null : plan);
        return copy ??= plan.Shell(original, ref this);
    }

    /// <summary>
    /// The place of an original's copy. An original not met before is entered, with the plan that completes its
    /// copy (null for none), and the place is null: the caller puts the shell there before it enters anything else.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [UnscopedRef]
    public ref object? Enter(object original, DeepPlan? plan)
    {
        if (_table != null)
        {
            return ref _table.Enter(original, plan);
        }

        int count = _count;
        int found = _small.Find(original, count);

        if (found >= 0)
        {
            return ref _small.Copies[found];
        }

        if (count >= DeepSmall.Capacity)
        {
            return ref Table().Enter(original, plan);
        }

        // The entries on the stack start empty, and a plan of null is not written.
        _small.Originals[count] = original;

        if (plan != null)
        {
            _small.Plans[count] = plan;
        }

        _count = count + 1;
        return ref _small.Copies[count];
    }

    /// <summary>
    /// <see cref="Enter"/> for an object whose copy is complete as its shell is made, reached from a loop over an
    /// array: the search of the table is compiled into the loop.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [UnscopedRef]
    public ref object? EnterLeaf(object original)
    {
        if (_table != null)
        {
            return ref _table.EnterLeaf(original);
        }

        return ref Enter(original, null);
    }

    /// <summary>Notes a dictionary or set to fill when every copy is complete.</summary>
    public void Defer(DeepFill fill) => Table().Fills.Add(fill);

    /// <summary>Makes the shell of an object not met before, then enters it: the shell may enter other objects first.</summary>
    private object EnterShell(object original, DeepPlan plan)
    {
        object copy = plan.Shell(original, ref this);
        Enter(original, ReferenceEquals(copy, original) || plan.Completion == null ? null : plan) = copy;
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
            // An entry the loop has taken is complete, or being completed.
            table.Enter(_small.Originals[i]!, i < _next ? null : _small.Plans[i]) = _small.Copies[i];
        }

        return table;
    }

    /// <summary>
    /// Completes the entries in order, those added meanwhile too, then fills what waited for complete keys.
    /// </summary>
    private void Complete()
    {
        // The entries may move to the table while a copy completes: then the table goes on with those not taken.
        while (_next < _count && _table == null)
        {
            int i = _next++;

            if (_small.Plans[i] is { } plan)
            {
                plan.Completion!(_small.Originals[i]!, _small.Copies[i]!, ref this);
            }
        }

        _table?.Complete(ref this);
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
/// in the order they were added; those whose copies are to be completed; and the dictionaries and sets to fill at
/// the end. Kept per thread for reuse; one that grew past <see cref="Keep"/> entries is dropped.
/// </summary>
/// <remarks>
/// Most objects are met once, so the table is built to answer "not met before" from little memory. Each bucket
/// has a byte of eight marks, and an entry sets the one that three more bits of its hash choose: an object whose
/// mark is not set is new, and neither its bucket nor an entry is read to find that out. Only an object whose
/// mark is set is looked for in the chain of its bucket.
/// </remarks>
internal sealed class DeepTable
{
    /// <summary>Keep a table for reuse, but not the storage of an unusually large graph.</summary>
    private const int Keep = 32 * 1024;

    /// <summary>The number of entries a table starts with room for, and of its buckets; a power of two.</summary>
    private const int Start = 64;

    /// <summary>The entries in the order they were added; the array is replaced as the table grows.</summary>
    private Entry[] _entries = new Entry[Start];
    private int _count;

    /// <summary>The first entry of each bucket, counted from 1 (0 for none), and the marks of its entries.</summary>
    private int[] _buckets = new int[Start];
    private byte[] _marks = new byte[Start];

    /// <summary>How far a hash is shifted to give its bucket: its highest bits choose it.</summary>
    private int _shift = 32 - 6;

    private List<DeepFill>? _fills;

    /// <summary>An original, its copy, the plan that completes the copy (null for none), its hash, and the entry after it in its bucket (-1 for none).</summary>
    private struct Entry
    {
        public object Original;
        public object? Copy;
        public DeepPlan? Plan;
        public uint Hash;
        public int Next;
    }

    /// <summary>The dictionaries and sets to fill when every copy is complete.</summary>
    public List<DeepFill> Fills => _fills ??= [];

    /// <summary>The copy of an original entered before, or null; <paramref name="hash"/> is what <see cref="Add"/> takes for it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? Find(object original, out uint hash)
    {
        hash = Hash(original);
        return IsMarked(hash) && IndexOf(original, hash) is >= 0 and int index ? _entries[index].Copy : null;
    }

    /// <summary>Enters an original that is not in the table and gives the place of its copy; <paramref name="hash"/> is the one <see cref="Find"/> gave.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref object? Add(object original, DeepPlan? plan, uint hash)
    {
        if (_count == _entries.Length)
        {
            Grow();
        }

        // A cleared or new entry has no plan: null is not written.
        if (plan != null)
        {
            _entries[_count].Plan = plan;
        }

        return ref Put(original, hash);
    }

    /// <summary>The place of an original's copy, entered if it is not in the table; see <see cref="DeepCopier.Enter"/>.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public ref object? Enter(object original, DeepPlan? plan)
    {
        uint hash = Hash(original);

        if (IsMarked(hash) && IndexOf(original, hash) is >= 0 and int index)
        {
            return ref _entries[index].Copy;
        }

        return ref Add(original, plan, hash);
    }

    /// <summary>
    /// <see cref="Enter"/> for an object with nothing to complete, compiled into the caller for an object whose mark
    /// shows that it is new and for one that is the first of its bucket.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref object? EnterLeaf(object original)
    {
        uint hash = Hash(original);

        if (IsMarked(hash))
        {
            // A bucket with a mark has an entry.
            ref Entry first = ref _entries[_buckets[hash >> _shift] - 1];

            if (ReferenceEquals(first.Original, original))
            {
                return ref first.Copy;
            }
        }
        else if (_count < _entries.Length)
        {
            return ref Put(original, hash);
        }

        return ref Enter(original, null);
    }

    /// <summary>
    /// Completes the entries in the order they were added, those added meanwhile too, then fills what waited for
    /// complete keys: the last noted first, since a collection reached through the keys of another is completed,
    /// and noted, after it.
    /// </summary>
    public void Complete(ref DeepCopier copier)
    {
        for (int i = 0; i < _count; i++)
        {
            // The table may grow while a copy completes, so nothing is held by reference across the call.
            ref Entry entry = ref _entries[i];
            entry.Plan?.Completion!(entry.Original, entry.Copy!, ref copier);
        }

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

        if (_count > _buckets.Length / 16)
        {
            // Many entries: one pass over the buckets costs less than finding each entry's.
            _buckets.AsSpan().Clear();
            _marks.AsSpan().Clear();
        }
        else
        {
            for (int i = 0; i < _count; i++)
            {
                uint bucket = _entries[i].Hash >> _shift;
                _buckets[bucket] = 0;
                _marks[bucket] = 0;
            }
        }

        _entries.AsSpan(0, _count).Clear();
        _count = 0;
        return true;
    }

    /// <summary>The identity hash code spread over 32 bits: the runtime's has fewer, and the highest choose the bucket.</summary>
    private static uint Hash(object original) => (uint)RuntimeHelpers.GetHashCode(original) * 0x9E3779B1;

    /// <summary>The mark of a hash in the byte of its bucket: the three bits below those of the bucket choose it.</summary>
    private static int Mark(uint hash, int shift) => 1 << (int)((hash >> (shift - 3)) & 7);

    /// <summary>Whether the mark of a hash is set; an original whose mark is not set is not in the table.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsMarked(uint hash) => (_marks[hash >> _shift] & Mark(hash, _shift)) != 0;

    /// <summary>The index of an original's entry, or -1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int IndexOf(object original, uint hash)
    {
        Entry[] entries = _entries;

        for (int index = _buckets[hash >> _shift] - 1; index >= 0; index = entries[index].Next)
        {
            if (ReferenceEquals(entries[index].Original, original))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Adds an original that is not in the table, which has room for it, and gives the place of its copy.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref object? Put(object original, uint hash)
    {
        int index = _count;
        ref Entry entry = ref _entries[index];
        entry.Original = original;
        entry.Hash = hash;
        entry.Next = LinkIn(_buckets, _marks, _shift, index, hash);
        _count = index + 1;
        return ref entry.Copy;
    }

    /// <summary>Puts an entry first in the chain of its bucket, sets its mark, and gives the entry that was first before it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LinkIn(int[] buckets, byte[] marks, int shift, int index, uint hash)
    {
        uint bucket = hash >> shift;
        int next = buckets[bucket] - 1;
        marks[bucket] |= (byte)Mark(hash, shift);
        buckets[bucket] = index + 1;
        return next;
    }

    /// <summary>
    /// Doubles the room for entries and the buckets. The larger arrays are made and filled before the table takes
    /// any of them, so that a table that memory runs out for stays as it is, and can be cleared and kept.
    /// </summary>
    private void Grow()
    {
        Entry[] entries = new Entry[_entries.Length * 2];
        int[] buckets = new int[entries.Length];
        byte[] marks = new byte[entries.Length];
        int shift = _shift - 1;
        Array.Copy(_entries, entries, _count);

        for (int i = 0; i < _count; i++)
        {
            entries[i].Next = LinkIn(buckets, marks, shift, i, entries[i].Hash);
        }

        _entries = entries;
        _buckets = buckets;
        _marks = marks;
        _shift = shift;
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


