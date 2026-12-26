namespace IsomerAce;

/// <summary>
/// What one dictionary on its own gives a target besides the keys of the target's members: the objects that are
/// built from keys with a member's name in front, <c>CustomerName</c> and <c>CustomerId</c> for <c>Customer</c>.
/// </summary>
/// <remarks>
/// Which keys a dictionary has is only known when it is read, so what it has for such objects is looked up here by its
/// keys, and compiled once for each set of them. A compiled method calls this only for a dictionary with keys it has
/// not found a member for, so one whose keys are all members' own costs a comparison of two numbers. What is known
/// for the last few lists of keys is kept as the dictionary hands them out, so that one more like them is only compared.
/// A dictionary of another class than the framework's that cannot list its keys has none. One instance serves one compiled method.
/// </remarks>
/// <param name="members">The members that can be such objects: the name the keys start with, empty for any key, and the names of a key of its own.</param>
/// <param name="options">What the caller configured for the pair.</param>
internal sealed class PrefixedKeys<TSource, TTarget>((string Name, string[] Own)[] members, MapOptions options)
{
    /// <summary>How many sets of keys are kept.</summary>
    private const int MaxShapes = 64;

    /// <summary>How many lists of keys are kept, how many are ever added, and how long one may be: keys can be data, and differ each time.</summary>
    private const int MaxLists = 8, MaxAdded = 64, MaxKeys = 64;

    private static readonly KeyReader Keys = KeyReader.Create();

    /// <summary>Whether the target is a type that is its text, or a number: the keys tell which of its constructors makes it, or that the first one is its value.</summary>
    private static readonly bool Text = TextTypes.IsKnown(typeof(TTarget));

    /// <summary>What the keys start with, without underscores.</summary>
    private readonly string[] _prefixes = [.. members.Select(member => SourceBinding.Loose(member.Name)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The names of the members' own keys: a member is not built from others where the dictionary has a value for one, by its own comparer.</summary>
    private readonly HashSet<string> _own = new(members.SelectMany(member => member.Own), StringComparer.OrdinalIgnoreCase);

    /// <summary>Every name the dictionary is asked for. A key that it takes for one of them is not a part of an object besides.</summary>
    private readonly string[] _asked = Text ? [] : Planner.Asked(typeof(TTarget));

    private readonly Lock _gate = new();
    private volatile Shape[] _shapes = [];
    private volatile KeyList[] _lists = [];
    private int _added;

    /// <summary>What a key has in front that this is for. The compiled method asks it before it calls this, for a source declared as the framework's dictionary.</summary>
    public KeyStarts Starts { get; } = new([.. members.Select(member => SourceBinding.Loose(member.Name))]);

    /// <summary>The keys of a dictionary in the order it hands them out, what compares them, and what is known for them; null where they give no object.</summary>
    private sealed record KeyList(string[] Keys, object? Comparer, Shape? Shape);

    /// <summary>
    /// The methods for the dictionaries with one set of keys that objects can be built from, and the same keys for the same
    /// <paramref name="Own"/> names, each compiled when it is wanted; <paramref name="Any"/> is false where the keys give no object.
    /// </summary>
    private sealed record Shape(string[] Keys, (string Name, string Key)[] Own, bool Any)
    {
        public Func<TSource, TTarget>? Whole;
        public Action<TSource, TTarget>? Complete;
        public Action<TSource, TTarget>? Fill;
    }

    /// <summary>The object <paramref name="made"/> of <paramref name="source"/> with the objects its keys hold in their places.</summary>
    public TTarget Complete(TSource source, TTarget made)
    {
        if (Find(source) is not { } shape)
        {
            return made;
        }

        if ((shape.Whole ?? shape.Complete as Delegate) == null)
        {
            Compile(shape);
        }

        if (shape.Whole != null)
        {
            return shape.Whole(source);
        }

        shape.Complete!(source, made);
        return made;
    }

    /// <summary>Puts the objects the keys of <paramref name="source"/> hold in their places in <paramref name="target"/>, which the caller fills.</summary>
    public void Fill(TSource source, TTarget target)
    {
        if (Find(source) is { } shape)
        {
            if (shape.Fill == null)
            {
                lock (_gate)
                {
                    MapSource keyed = MapSources.ForOne(typeof(TSource), shape.Keys, shape.Own);
                    shape.Fill ??= Planner.Prefixed(typeof(TTarget), keyed, options, construct: false) is { } plan
                        ? PlanEmitter.Complete<TSource, TTarget>(keyed, plan, filled: true)
                        : static (_, _) => { };
                }
            }

            shape.Fill(source, target);
        }
    }

    /// <summary>The method that makes a target of <paramref name="source"/> with the objects its keys hold; null where they hold none.</summary>
    public Func<TSource, TTarget>? Whole(TSource source)
    {
        if (Find(source) is not { } shape)
        {
            return null;
        }

        if (shape.Whole == null)
        {
            lock (_gate)
            {
                shape.Whole ??= CreateWhole(shape);
            }
        }

        return shape.Whole;
    }

    private Func<TSource, TTarget> CreateWhole(Shape shape)
        => PlanEmitter.Create<TSource, TTarget>(
            Text ? MapSources.ForKeys(typeof(TSource), shape.Keys)! : MapSources.ForOne(typeof(TSource), shape.Keys, shape.Own), options).Map;

    /// <summary>An object that only its constructor takes, and a struct, are made again; any other is put in an object that is there.</summary>
    private void Compile(Shape shape)
    {
        lock (_gate)
        {
            if ((shape.Whole ?? shape.Complete as Delegate) != null)
            {
                return;
            }

            MapSource keyed = MapSources.ForOne(typeof(TSource), shape.Keys, shape.Own);
            ObjectPlan plan = Planner.Prefixed(typeof(TTarget), keyed, options, construct: true)!;

            if (typeof(TTarget).IsValueType || Array.Exists(plan.Arguments, argument => argument is BuildPlan))
            {
                shape.Whole = CreateWhole(shape);
            }
            else
            {
                shape.Complete = PlanEmitter.Complete<TSource, TTarget>(keyed, plan, filled: false);
            }
        }
    }

    /// <summary>What is known for the keys of <paramref name="source"/> that an object can be built from; null where there is no such object.</summary>
    private Shape? Find(TSource source)
    {
        if (!KeyStarts.IsAskedFirst(typeof(TSource)) && !Keys.MayStart(source!, Starts))
        {
            return null;
        }

        KeyList[] lists = _lists;

        if (Keys.Match(source!, lists) is >= 0 and int known)
        {
            Shape? found = lists[known].Shape;
            Starts.Expected = found != null;
            return found;
        }

        // Nothing has been asked where such a key was expected.
        Starts.Expected = false;

        if (!Keys.MayStart(source!, Starts))
        {
            return null;
        }

        List<string> keys = Keys.List(source!);
        Shape? shape = FindShape(source, keys);
        Starts.Expected = shape != null;

        if (keys.Count <= MaxKeys && Volatile.Read(ref _added) < MaxAdded)
        {
            lock (_gate)
            {
                _added++;
                _lists = [new KeyList([.. keys], Keys.Comparer(source!), shape), .. _lists.Take(MaxLists - 1)];
            }
        }

        return shape;
    }

    private Shape? FindShape(TSource source, List<string> keys)
    {
        List<string>? found = null;

        foreach (string key in keys)
        {
            string loose = SourceBinding.Loose(key);

            foreach (string prefix in _prefixes)
            {
                if (loose.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    (found ??= []).Add(key);
                    break;
                }
            }
        }

        if (found == null)
        {
            return null;
        }

        // In whatever order a dictionary hands out its keys, it is the same shape, unless the first of them is the value.
        if (!Text)
        {
            found.Sort(StringComparer.Ordinal);
        }

        List<(string Name, string Key)> own = [];

        foreach (string name in _asked)
        {
            if (Keys.Own(source!, name, keys) is { } key && (_own.Contains(name) || found.Contains(key)))
            {
                own.Add((name, key));
            }
        }

        Shape shape = Known(found, own) ?? Add([.. found], [.. own]);
        return shape.Any ? shape : null;
    }

    private Shape? Known(List<string> keys, List<(string Name, string Key)> own)
    {
        foreach (Shape shape in _shapes)
        {
            if (shape.Keys.AsSpan().SequenceEqual(keys.ToArray()) && shape.Own.AsSpan().SequenceEqual(own.ToArray()))
            {
                return shape;
            }
        }

        return null;
    }

    private Shape Add(string[] keys, (string Name, string Key)[] own)
    {
        lock (_gate)
        {
            // Another thread may have made it while this one waited.
            if (Known([.. keys], [.. own]) is { } known)
            {
                return known;
            }

            bool any = Text || Planner.Prefixed(typeof(TTarget), MapSources.ForOne(typeof(TSource), keys, own), options, construct: !typeof(TTarget).IsAbstract) != null;
            Shape added = new(keys, own, any);

            // The newest first; the oldest goes when there are too many.
            _shapes = [added, .. _shapes.Take(MaxShapes - 1)];
            return added;
        }
    }

    /// <summary>Reads the keys of a dictionary, whose class is known only at run time.</summary>
    private abstract class KeyReader
    {
        public static KeyReader Create()
        {
            Type value = DictionarySource.Lookup(typeof(TSource))!.GetParameters()[1].ParameterType.GetElementType()!;
            return (KeyReader)Activator.CreateInstance(typeof(KeyReader<>).MakeGenericType(typeof(TSource), typeof(TTarget), value))!;
        }

        /// <summary>False where no key of the dictionary has one of <paramref name="starts"/> in front; true where one may have, and for a class whose keys are not listed at no cost.</summary>
        public abstract bool MayStart(object dictionary, KeyStarts starts);

        /// <summary>Which of <paramref name="lists"/> has the keys of the dictionary, in its order; -1 for none, and for a class whose keys are not listed at no cost.</summary>
        public abstract int Match(object dictionary, KeyList[] lists);

        /// <summary>The keys, in the order of the dictionary.</summary>
        public abstract List<string> List(object dictionary);

        /// <summary>What says which keys are the same, for the framework's own dictionary; null for another, which <see cref="Match"/> does not compare.</summary>
        public abstract object? Comparer(object dictionary);

        /// <summary>The one of <paramref name="keys"/> that the dictionary has a value under when it is asked for <paramref name="name"/>; null where it has none.</summary>
        public abstract string? Own(object dictionary, string name, List<string> keys);
    }

    private sealed class KeyReader<TValue> : KeyReader
    {
        private delegate bool Lookup(TSource dictionary, string name, out TValue value);

        /// <summary>The method that the compiled methods ask too.</summary>
        private static readonly Lookup Ask = (Lookup)Delegate.CreateDelegate(typeof(Lookup), null, DictionarySource.Lookup(typeof(TSource))!);

        public override bool MayStart(object dictionary, KeyStarts starts)
            => dictionary is not Dictionary<string, TValue> entries || KeyStarts.MayStart(entries, starts);

        public override int Match(object dictionary, KeyList[] lists)
        {
            if (dictionary.GetType() != typeof(Dictionary<string, TValue>))
            {
                return -1;
            }

            Dictionary<string, TValue> entries = (Dictionary<string, TValue>)dictionary;
            IEqualityComparer<string> comparer = entries.Comparer;

            for (int i = 0; i < lists.Length; i++)
            {
                if (lists[i].Keys.Length == entries.Count && Equals(lists[i].Comparer, comparer) && Has(entries, lists[i].Keys))
                {
                    return i;
                }
            }

            return -1;
        }

        private static bool Has(Dictionary<string, TValue> entries, string[] keys)
        {
            int place = 0;

            foreach (KeyValuePair<string, TValue> entry in entries)
            {
                if (!string.Equals(entry.Key, keys[place++]))
                {
                    return false;
                }
            }

            return true;
        }

        public override object? Comparer(object dictionary) => (dictionary as Dictionary<string, TValue>)?.Comparer;

        public override string? Own(object dictionary, string name, List<string> keys)
        {
            try
            {
                if (!Ask((TSource)dictionary, name, out _))
                {
                    return null;
                }
            }
            catch (Exception) when (dictionary is not Dictionary<string, TValue>)
            {
                // Such a class may only be asked for what the object is made of.
                return null;
            }

            if (keys.Contains(name))
            {
                return name;
            }

            if (dictionary is Dictionary<string, TValue> entries)
            {
                return keys.Find(key => entries.Comparer.Equals(key, name)) ?? name;
            }

            // Another class does not say which key it took for the name: the one that is most like it.
            return keys.Find(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                ?? keys.Find(key => string.Equals(SourceBinding.Loose(key), SourceBinding.Loose(name), StringComparison.OrdinalIgnoreCase))
                ?? name;
        }

        public override List<string> List(object dictionary)
        {
            List<string> keys = [];

            try
            {
                foreach (KeyValuePair<string, TValue> entry in (IEnumerable<KeyValuePair<string, TValue>>)dictionary)
                {
                    keys.Add(entry.Key);
                }
            }
            catch (Exception) when (dictionary.GetType() != typeof(Dictionary<string, TValue>))
            {
                // It can be asked for a key and does not say which ones it has.
                keys.Clear();
            }

            return keys;
        }
    }
}

/// <summary>
/// Tells at the cost of a character or two that a key does not have one of some names in front, in any case and with
/// underscores anywhere. Of a key with an underscore or a character beyond ASCII where it matters it does not tell.
/// </summary>
/// <param name="names">The names, without underscores; an empty one is in front of every key.</param>
internal sealed class KeyStarts(string[] names)
{
    /// <summary>One bit for each first character, by its last five bits, which are the same for both cases of a letter; an underscore has one too.</summary>
    private readonly uint _first = Bits(names, 0);

    /// <summary>The same for the second character.</summary>
    private readonly uint _second = Bits(names, 1);

    private volatile bool _expected;

    /// <summary>Whether the last dictionary had such a key: the next one is then compared with it at once, instead of being looked through first.</summary>
    public bool Expected
    {
        get => _expected;
        set
        {
            // Read by every thread that maps, so written only where it changes.
            if (_expected != value)
            {
                _expected = value;
            }
        }
    }

    /// <summary>Whether a compiled method for <paramref name="source"/> calls <see cref="MayStart{TValue}"/> itself.</summary>
    public static bool IsAskedFirst(Type source) => source.IsGenericType && source.GetGenericTypeDefinition() == typeof(Dictionary<,>);

    /// <summary>False where no key of <paramref name="entries"/> has one of the names in front; true where one may have, where one is expected, and for a class derived from the framework's.</summary>
    public static bool MayStart<TValue>(Dictionary<string, TValue> entries, KeyStarts starts)
        => starts._expected || AnyMayStart(entries, starts);

    private static bool AnyMayStart<TValue>(Dictionary<string, TValue> entries, KeyStarts starts)
    {
        if (entries.GetType() != typeof(Dictionary<string, TValue>))
        {
            return true;
        }

        uint bits = starts._first;

        // Without the try block of a foreach, which keeps the enumerator out of the registers; it holds nothing to dispose of.
        Dictionary<string, TValue>.Enumerator each = entries.GetEnumerator();

        while (each.MoveNext())
        {
            string key = each.Current.Key;

            // The first character of most keys tells; an empty key is left to the comparison.
            if ((key.Length == 0 || key[0] > 127 || ((bits >> key[0]) & 1) != 0) && starts.MayStart(key))
            {
                return true;
            }
        }

        return false;
    }

    private static uint Bits(string[] names, int place)
        => names.Aggregate(1u << '_', (bits, name) => name.Length <= place || name[place] > 127 ? uint.MaxValue : bits | (1u << name[place]));

    private bool MayStart(string key)
    {
        // The second character of most others tells, unless it is the first one behind an underscore.
        if (key.Length > 1 && key[1] <= 127 && ((_second >> key[1]) & 1) == 0 && key[0] != '_')
        {
            return false;
        }

        foreach (string name in names)
        {
            if (MayStart(key, name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="key"/> may be <paramref name="name"/> with more behind it; the name alone is a member's own key.</summary>
    private static bool MayStart(string key, string name)
    {
        for (int i = 0; i < name.Length; i++)
        {
            if (i == key.Length)
            {
                return false;
            }

            char one = key[i], other = name[i];

            if (one == '_' || (one | other) > 127)
            {
                return true;
            }

            // The two cases of a letter differ in one bit.
            if (((one ^ other) & ~0x20) != 0)
            {
                return false;
            }
        }

        return name.Length == 0 || key.Length > name.Length;
    }
}
