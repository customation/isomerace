namespace IsomerAce;

/// <summary>
/// How a value of <typeparamref name="T"/> held by a dictionary or a set is copied: as it is, as a
/// reference, as a struct completed where it lies, or by a registered function.
/// </summary>
internal abstract class DeepValue<T>
{
    /// <summary>Whether every value is passed on as it is, so that the copy of a value is the value.</summary>
    public virtual bool Passes => false;

    /// <summary>The copy of a value.</summary>
    public abstract T Copy(T value, ref DeepCopier copier);

    /// <summary>How values of <typeparamref name="T"/> are copied under a registry.</summary>
    public static DeepValue<T> For(DeepRegistry registry)
    {
        Type type = typeof(T);

        if (!registry.SlotNeedsWork(type))
        {
            return new Passed();
        }

        if (!type.IsValueType)
        {
            return new Reference();
        }

        return registry.StructUse(type) is DeepUse<T> use
            ? new Used(use)
            : new Struct(registry);
    }

    /// <summary>The copy of a reference, which a function registered with <see cref="Mapper.CopyWith{T}"/> may have made of another class: checked.</summary>
    public static T Fit(object copy, object original)
        => copy is T fit ? fit : throw DeepUse.Unfit(copy, original, typeof(T));

    private sealed class Passed : DeepValue<T>
    {
        public override bool Passes => true;

        public override T Copy(T value, ref DeepCopier copier) => value;
    }

    private sealed class Reference : DeepValue<T>
    {
        private readonly DeepSite _site = new();

        public override T Copy(T value, ref DeepCopier copier)
            => value is null ? value : Fit(copier.CopyAny(value, _site), value);
    }

    /// <summary>A struct completed where it lies, by a method compiled on first use.</summary>
    private sealed class Struct(DeepRegistry registry) : DeepValue<T>
    {
        private DeepStructCompletion<T>? _complete;

        public override T Copy(T value, ref DeepCopier copier)
        {
            (_complete ?? Compile())(ref value, ref copier);
            return value;
        }

        private DeepStructCompletion<T> Compile()
        {
            lock (registry.Gate)
            {
                return _complete ??= DeepEmitter.CompleteStruct<T>(registry);
            }
        }
    }

    private sealed class Used(DeepUse<T> use) : DeepValue<T>
    {
        public override T Copy(T value, ref DeepCopier copier)
        {
            use.Replace(ref value);
            return value;
        }
    }
}

/// <summary>
/// A <see cref="Dictionary{TKey, TValue}"/> built anew: with the comparer of the original (copied, if it
/// is not passed on) and the copies of the keys and values, so that a key compared by reference is found
/// in the copy. Where the keys and the comparer are passed on as they are, it is filled as it is completed;
/// otherwise when every copy is complete, so that a copied key or comparer is complete when a key is hashed.
/// Either way the entries are added in the order the original enumerates them.
/// </summary>
internal sealed class DeepDictionaryPlan<TKey, TValue> : DeepPlan
    where TKey : notnull
{
    private readonly DeepSite _comparer = new();
    private readonly DeepValue<TKey> _key;
    private readonly DeepValue<TValue> _value;
    private readonly bool _whole;

    public DeepDictionaryPlan(DeepRegistry registry)
        : base(typeof(Dictionary<TKey, TValue>), passes: false, shellFirst: true)
    {
        _key = DeepValue<TKey>.For(registry);
        _value = DeepValue<TValue>.For(registry);
        _whole = _key.Passes && _value.Passes;
        Completion = Complete;
    }

    public override object Shell(object original, ref DeepCopier copier)
    {
        Dictionary<TKey, TValue> dictionary = (Dictionary<TKey, TValue>)original;
        IEqualityComparer<TKey> comparer = ComparerOf(dictionary, ref copier);

        // Keys, values and comparer passed on as they are: the copy is complete as it is made.
        return _whole && ReferenceEquals(comparer, dictionary.Comparer)
            ? new Dictionary<TKey, TValue>(dictionary, comparer)
            : new Dictionary<TKey, TValue>(dictionary.Count, comparer);
    }

    /// <summary>The comparer of the copy: the original's where it is passed on, else its copy.</summary>
    private IEqualityComparer<TKey> ComparerOf(Dictionary<TKey, TValue> dictionary, ref DeepCopier copier)
        => DeepValue<IEqualityComparer<TKey>>.Fit(copier.CopyAny(dictionary.Comparer, _comparer), dictionary.Comparer);

    private void Complete(object original, object copy, ref DeepCopier copier)
    {
        Dictionary<TKey, TValue> from = (Dictionary<TKey, TValue>)original;
        Dictionary<TKey, TValue> to = (Dictionary<TKey, TValue>)copy;

        if (ReferenceEquals(ComparerOf(from, ref copier), from.Comparer))
        {
            if (_whole)
            {
                return;
            }

            if (_key.Passes)
            {
                foreach (KeyValuePair<TKey, TValue> entry in from)
                {
                    to.Add(entry.Key, _value.Copy(entry.Value, ref copier));
                }

                return;
            }
        }

        KeyValuePair<TKey, TValue>[] entries = new KeyValuePair<TKey, TValue>[from.Count];
        int count = 0;

        foreach (KeyValuePair<TKey, TValue> entry in from)
        {
            entries[count++] = new KeyValuePair<TKey, TValue>(_key.Copy(entry.Key, ref copier), _value.Copy(entry.Value, ref copier));
        }

        copier.Defer(new Entries(to, entries));
    }

    private sealed class Entries(Dictionary<TKey, TValue> to, KeyValuePair<TKey, TValue>[] entries) : DeepFill
    {
        public override void Fill()
        {
            foreach (KeyValuePair<TKey, TValue> entry in entries)
            {
                to.Add(entry.Key, entry.Value);
            }
        }
    }
}

/// <summary>A <see cref="HashSet{T}"/> built anew, as <see cref="DeepDictionaryPlan{TKey, TValue}"/> builds a dictionary.</summary>
internal sealed class DeepSetPlan<T> : DeepPlan
{
    private readonly DeepSite _comparer = new();
    private readonly DeepValue<T> _item;

    public DeepSetPlan(DeepRegistry registry)
        : base(typeof(HashSet<T>), passes: false, shellFirst: true)
    {
        _item = DeepValue<T>.For(registry);
        Completion = Complete;
    }

    public override object Shell(object original, ref DeepCopier copier)
    {
        HashSet<T> set = (HashSet<T>)original;
        IEqualityComparer<T> comparer = ComparerOf(set, ref copier);

        if (_item.Passes && ReferenceEquals(comparer, set.Comparer))
        {
            // Items and comparer passed on as they are: the copy is complete as it is made.
            return new HashSet<T>(set, comparer);
        }
#if NETSTANDARD2_0
        return new HashSet<T>(comparer);
#else
        return new HashSet<T>(set.Count, comparer);
#endif
    }

    /// <summary>The comparer of the copy: the original's where it is passed on, else its copy.</summary>
    private IEqualityComparer<T> ComparerOf(HashSet<T> set, ref DeepCopier copier)
        => DeepValue<IEqualityComparer<T>>.Fit(copier.CopyAny(set.Comparer, _comparer), set.Comparer);

    private void Complete(object original, object copy, ref DeepCopier copier)
    {
        HashSet<T> from = (HashSet<T>)original;
        HashSet<T> to = (HashSet<T>)copy;

        if (_item.Passes && ReferenceEquals(ComparerOf(from, ref copier), from.Comparer))
        {
            return;
        }

        T[] items = new T[from.Count];
        int count = 0;

        foreach (T item in from)
        {
            items[count++] = _item.Copy(item, ref copier);
        }

        copier.Defer(new Items(to, items));
    }

    private sealed class Items(HashSet<T> to, T[] items) : DeepFill
    {
        public override void Fill()
        {
            foreach (T item in items)
            {
                to.Add(item);
            }
        }
    }
}
