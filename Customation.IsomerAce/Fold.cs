using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Customation.IsomerAce;

/// <summary>
/// A compiled fold: many source items into fewer objects. The rows of a join
/// into orders that each hold their lines.
/// </summary>
/// <remarks>
/// The step takes one item into the state of a run. A run starts with
/// <see cref="Begin"/> and ends with <see cref="Results"/>. The state is one
/// object per level of the fold: the outermost objects first, then one for
/// each collection whose elements have to be recognised.
/// </remarks>
/// <param name="step">Takes one source item into the state.</param>
/// <param name="levels">The classes of the state's objects.</param>
internal sealed class CompiledFold<TSource, TTarget>(Action<TSource, object[]> step, Type[] levels)
{
    private readonly Func<object>[] _levels = [.. levels.Select(Factory)];

    /// <summary>Takes one source item into the state of a run.</summary>
    public Action<TSource, object[]> Step => step;

    /// <summary>The state of a new run.</summary>
    public object[] Begin()
    {
        object[] state = new object[_levels.Length];

        for (int i = 0; i < state.Length; i++)
        {
            state[i] = _levels[i]();
        }

        return state;
    }

    /// <summary>What the run has made: one object per key, in the order the keys first came.</summary>
    public static List<TTarget> Results(object[] state) => ((FoldRoots<TTarget>)state[0]).Items;

    private static Func<object> Factory(Type level)
        => typeof(CompiledFold<TSource, TTarget>)
            .GetMethod(nameof(New), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .MakeGenericMethod(level)
            .CreateDelegate<Func<object>>();

    private static object New<TLevel>() where TLevel : new() => new TLevel();
}

/// <summary>The outermost objects of a run, whatever their key is.</summary>
internal abstract class FoldRoots<T>
{
    public readonly List<T> Items = [];
}

/// <summary>
/// The outermost objects of a run, by key. Called from compiled steps:
/// <c>if (!roots.Find(key)) roots.Add(new ...); item = roots.Current;</c>
/// </summary>
/// <remarks>
/// Items of one object usually come together, so the key of the previous
/// item is compared first. Beyond that there are two ways of knowing whether
/// a key has been seen:
/// <para>
/// While the keys come in order, rising or falling, a key beyond the last
/// one is new, and nothing is looked up. A query sorted by its key runs like
/// this to the end.
/// </para>
/// <para>
/// The first key that breaks the order puts every key so far in a table,
/// and from then on each key is looked up there. Keys that cannot be put in
/// order (a composite key) start this way.
/// </para>
/// </remarks>
internal sealed class FoldRoots<TKey, T> : FoldRoots<T> where TKey : notnull
{
    /// <summary>How keys are ordered; null for keys that are not. Text by its characters, as it is compared for equality.</summary>
    private static readonly IComparer<TKey>? Order
        = typeof(TKey) == typeof(string) ? (IComparer<TKey>)StringComparer.Ordinal
        : typeof(IComparable<TKey>).IsAssignableFrom(typeof(TKey)) && !typeof(TKey).IsGenericType ? Comparer<TKey>.Default
        : null;

    /// <summary>While the keys come in order: every key, at the position of its object.</summary>
    private List<TKey>? _keys = Order != null ? [] : null;

    /// <summary>Once they do not: where the object of each key is.</summary>
    private Dictionary<TKey, int>? _positions = Order != null ? null : [];

    private TKey _lastKey = default!;
    private bool _any;

    /// <summary>Whether the keys rise (1) or fall (-1); 0 until two have come.</summary>
    private int _direction;

    /// <summary>The object of the key last looked for, once it is there.</summary>
    public T Current { get; private set; } = default!;

    /// <summary>
    /// Whether an object with <paramref name="key"/> is there; it is then
    /// <see cref="Current"/>. When not, the caller makes it and calls <see cref="Add"/>.
    /// </summary>
    public bool Find(TKey key)
    {
        if (_any && EqualityComparer<TKey>.Default.Equals(key, _lastKey))
        {
            return true;
        }

        return _positions == null ? FindInOrder(key) : FindByKey(key);
    }

    private bool FindInOrder(TKey key)
    {
        if (_any)
        {
            int direction = Math.Sign(Order!.Compare(key, _lastKey));

            if (direction == 0 || (_direction != 0 && direction != _direction))
            {
                // Out of order: this key may have come before. From here on keys are looked up.
                Dictionary<TKey, int> positions = new(_keys!.Count * 2);

                for (int i = 0; i < _keys.Count; i++)
                {
                    positions.TryAdd(_keys[i], i);
                }

                _positions = positions;
                _keys = null;
                return FindByKey(key);
            }

            _direction = direction;
        }

        _keys!.Add(key);
        _lastKey = key;
        _any = true;
        return false;
    }

    private bool FindByKey(TKey key)
    {
        ref int position = ref CollectionsMarshal.GetValueRefOrAddDefault(_positions!, key, out bool exists);
        _lastKey = key;
        _any = true;

        if (exists)
        {
            Current = Items[position];
            return true;
        }

        // Where Add will put it.
        position = Items.Count;
        return false;
    }

    /// <summary>Takes the object for the key that <see cref="Find"/> did not have.</summary>
    public void Add(T item)
    {
        Items.Add(item);
        Current = item;
    }
}

/// <summary>
/// The elements of one collection member that have been made in a run, by
/// the object they are in and their key. Only for collections whose elements
/// can come in several items.
/// </summary>
internal sealed class FoldChildren<TKey, T> where TKey : notnull
{
    private readonly Dictionary<Slot, T> _seen = [];
    private object? _lastOwner;
    private TKey _lastKey = default!;
    private T _current = default!;

    /// <summary>The element last looked for, once it is there.</summary>
    public T Current => _current;

    /// <summary>
    /// Whether <paramref name="owner"/> has an element with <paramref name="key"/>;
    /// it is then <see cref="Current"/>. When not, the caller makes it and calls <see cref="Add"/>.
    /// </summary>
    public bool Find(object owner, TKey key)
    {
        if (ReferenceEquals(owner, _lastOwner) && EqualityComparer<TKey>.Default.Equals(key, _lastKey))
        {
            return true;
        }

        _lastOwner = owner;
        _lastKey = key;
        return _seen.TryGetValue(new Slot(owner, key), out _current!);
    }

    /// <summary>Takes the element that <see cref="Find"/> did not have.</summary>
    public void Add(T item)
    {
        _seen.Add(new Slot(_lastOwner!, _lastKey), item);
        _current = item;
    }

    /// <summary>An owner, by reference, and a key. A class may define equality of its own; that must not merge two owners.</summary>
    private readonly struct Slot(object owner, TKey key) : IEquatable<Slot>
    {
        private readonly object _owner = owner;
        private readonly TKey _key = key;

        public bool Equals(Slot other)
            => ReferenceEquals(_owner, other._owner) && EqualityComparer<TKey>.Default.Equals(_key, other._key);

        public override bool Equals(object? obj) => obj is Slot other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(_owner), _key);
    }
}

/// <summary>
/// The folds of a pair whose source is a dictionary, one per set of keys.
/// A dictionary on its own has whatever keys it turns out to have; many
/// mapped together are taken to be alike, as the rows of a table are, and
/// the keys of the first say which members and collections there are.
/// </summary>
internal static class KeyedFolds<TSource, TTarget>
{
    private const int MaxShapes = 16;

    /// <summary>Whether the pair is a dictionary onto a class with a collection member at all.</summary>
    public static readonly bool Possible
        = !typeof(TTarget).IsValueType
            && DictionarySource.Lookup(typeof(TSource)) != null
            && TargetBinding.Collections(typeof(TTarget)).Count > 0;

    private static readonly Lock Gate = new();
    private static Func<object, string[]>? _keysOf;
    private static volatile (string[] Keys, MapOptions Options, CompiledFold<TSource, TTarget>? Fold)[] _shapes = [];

    /// <summary>The fold for dictionaries with the keys of <paramref name="first"/>, or null when nothing is collected from them.</summary>
    public static CompiledFold<TSource, TTarget>? For(TSource first)
    {
        // In whatever order a dictionary hands out its keys, it is the same shape.
        string[] keys = (_keysOf ??= KeyReader())(first!);
        Array.Sort(keys, StringComparer.Ordinal);
        MapOptions options = Mapper<TSource, TTarget>.Options;

        foreach ((string[] known, MapOptions compiledFor, CompiledFold<TSource, TTarget>? fold) in _shapes)
        {
            // A pair configured anew has new options, and its old folds no longer apply.
            if (ReferenceEquals(compiledFor, options) && known.AsSpan().SequenceEqual(keys))
            {
                return fold;
            }
        }

        lock (Gate)
        {
            // Another thread may have made it while this one waited.
            foreach ((string[] known, MapOptions compiledFor, CompiledFold<TSource, TTarget>? fold) in _shapes)
            {
                if (ReferenceEquals(compiledFor, options) && known.AsSpan().SequenceEqual(keys))
                {
                    return fold;
                }
            }

            CompiledFold<TSource, TTarget>? added = PlanEmitter.Fold<TSource, TTarget>(MapSources.ForKeys(typeof(TSource), keys)!, options);

            // The newest first; the oldest goes when there are too many, and so do those of options no longer in use.
            _shapes =
            [
                (keys, options, added),
                .. _shapes.Where(shape => ReferenceEquals(shape.Options, options)).Take(MaxShapes - 1),
            ];

            return added;
        }
    }

    private static Func<object, string[]> KeyReader()
    {
        Type value = DictionarySource.Lookup(typeof(TSource))!.GetParameters()[1].ParameterType.GetElementType()!;

        return typeof(KeyedFolds<TSource, TTarget>)
            .GetMethod(nameof(Keys), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .MakeGenericMethod(value)
            .CreateDelegate<Func<object, string[]>>();
    }

    private static string[] Keys<TValue>(object dictionary)
        => [.. ((IEnumerable<KeyValuePair<string, TValue>>)dictionary).Select(pair => pair.Key)];
}
