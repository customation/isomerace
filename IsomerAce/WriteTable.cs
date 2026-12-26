using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace IsomerAce;

/// <summary>The methods made during one compilation, kept apart until the outermost one is made.</summary>
internal sealed class WriteScope
{
    public Dictionary<(Type Type, bool Named), WriterMethod> Made { get; } = [];
}

/// <summary>
/// The compiled methods of a target, one per type and context. A target has
/// one for everything it writes; an unregistered source has one of its own,
/// so that its item type is read through that source and not the registry.
/// A table is of one target, and every method it compiles has that target's
/// limit on depth as a constant: targets with different limits share no method.
/// </summary>
/// <remarks>
/// A hit takes no lock. A method is compiled under the lock, together with the
/// methods for the types it refers to, and all of them are kept only when the
/// outermost one is made: a method that refers to one that failed is not kept.
/// </remarks>
internal sealed class WriteTable<TWriter, TName>
{
    private readonly Lock _gate = new();
    private readonly Target<TWriter, TName> _target;
    private readonly (Type Type, Func<MapSource> Make)? _own;
    private readonly ConcurrentDictionary<Type, WriterMethod> _elements = new();
    private readonly ConcurrentDictionary<Type, WriterMethod> _named = new();
    private readonly ConcurrentDictionary<Type, RuntimeWriter<TWriter, TName>> _runtime = new();
    private readonly ConcurrentDictionary<string, TName> _keys = new();
    private int _keyCount;
    private readonly ConcurrentDictionary<Type, Delegate> _many = new();
    private readonly ConcurrentDictionary<Type, Delegate?> _manyAwaited = new();
    private readonly ConcurrentDictionary<Type, object> _states = new();

    /// <param name="target">The target the methods are for.</param>
    /// <param name="own">The item type of a source that is not registered, and how to make its source for one compilation; null for the registry's sources.</param>
    public WriteTable(Target<TWriter, TName> target, (Type Type, Func<MapSource> Make)? own)
    {
        _target = target;
        _own = own;
    }

    public Target<TWriter, TName> Target => _target;

    public TargetWrites<TWriter, TName> Writes => _target.Writes;

    /// <summary>Whether items of <paramref name="type"/> are read through a source of their own, whatever else the type is.</summary>
    public bool IsSource(Type type) => MapSources.IsRegistered(type) || (_own is { } own && own.Type == type);

    /// <summary>Whether items of <paramref name="type"/> are the item type of the source this table is for, which is not registered.</summary>
    public bool IsOwn(Type type) => _own is { } own && own.Type == type;

    /// <summary>The source that reads from <paramref name="type"/>, for one compilation.</summary>
    public MapSource SourceFor(Type type) => _own is { } own && own.Type == type ? own.Make() : MapSources.For(type);

    /// <summary>
    /// What a kind of source keeps for this target, such as the methods for
    /// the shapes it has met: made once for each type of state.
    /// </summary>
    /// <param name="make">Makes the state the first time it is asked for.</param>
    public TState State<TState>(Func<WriteTable<TWriter, TName>, TState> make) where TState : class
        => (TState)_states.GetOrAdd(typeof(TState), _ => make(this));

    /// <summary>
    /// Whether the shape of a <paramref name="type"/> is only known from an item:
    /// a row, a record of a reader, a table, an item declared as <see cref="object"/>.
    /// </summary>
    public bool NeedsSample(Type type) => !IsSource(type) && WriteKinds.IsKind(type);

    /// <summary>Calls what begins a collection without a name.</summary>
    public void BeginItems(TWriter writer) => ((Action<TWriter>?)Writes.Items?.Begin)?.Invoke(writer);

    /// <summary>Calls what ends a collection without a name.</summary>
    public void EndItems(TWriter writer) => ((Action<TWriter>?)Writes.Items?.End)?.Invoke(writer);

    /// <summary>Writes an item that is null.</summary>
    public void WriteNullElement(TWriter writer) => Writes.PutNullElement?.Invoke(writer);

    /// <summary>
    /// The most names of dictionary keys a target keeps. A key that comes when
    /// they are kept is named again each time it is written.
    /// </summary>
    internal const int MaxKeyNames = 1024;

    /// <summary>
    /// The name a dictionary's key is written under. The key function runs once
    /// for each distinct key, up to <see cref="MaxKeyNames"/> keys: after that a
    /// key that is not kept is named for the one write.
    /// </summary>
    public TName KeyName(string key)
    {
        if (_keys.TryGetValue(key, out TName? name))
        {
            return name;
        }

        // Full: a key that is not kept is named for this write, and nothing is shared.
        if (Volatile.Read(ref _keyCount) >= MaxKeyNames)
        {
            return _target.KeyName(key);
        }

        lock (_gate)
        {
            if (_keys.TryGetValue(key, out name))
            {
                return name;
            }

            name = _target.KeyName(key);

            if (_keyCount < MaxKeyNames)
            {
                _keys[key] = name;
                _keyCount++;
            }

            return name;
        }
    }

    /// <summary>
    /// The method that writes a <paramref name="type"/> in a context: compiled
    /// if it is not yet, and kept. Its type is <c>Action&lt;T, TWriter, int&gt;</c>
    /// without a name and <c>Action&lt;T, TWriter, TName, int&gt;</c> with one: the
    /// last argument is how many objects, collections and dictionaries the item is inside.
    /// </summary>
    public WriterMethod Method(Type type, bool named)
    {
        ConcurrentDictionary<Type, WriterMethod> kept = named ? _named : _elements;

        if (kept.TryGetValue(type, out WriterMethod? method))
        {
            return method;
        }

        lock (_gate)
        {
            if (kept.TryGetValue(type, out method))
            {
                return method;
            }

            Writes.Fix();

            // An item declared as an object is written as the class it is, whatever the target puts for an object.
            if (type == typeof(object) && !named && !IsSource(type))
            {
                method = ByClass();
                _elements[type] = method;
                return method;
            }

            WriteScope scope = new();
            method = Method(type, named, scope);

            foreach (((Type made, bool isNamed), WriterMethod holder) in scope.Made)
            {
                (isNamed ? _named : _elements)[made] = holder;
            }

            return method;
        }
    }

    /// <summary>The method, made within <paramref name="scope"/> if it is neither kept nor made there.</summary>
    public WriterMethod Method(Type type, bool named, WriteScope scope)
    {
        if ((named ? _named : _elements).TryGetValue(type, out WriterMethod? method) || scope.Made.TryGetValue((type, named), out method))
        {
            return method;
        }

        Type delegateType = named
            ? typeof(Action<,,,>).MakeGenericType(type, typeof(TWriter), typeof(TName), typeof(int))
            : typeof(Action<,,>).MakeGenericType(type, typeof(TWriter), typeof(int));

        if (!named && !IsSource(type) && type != typeof(object) && WriteKinds.IsKind(type))
        {
            method = KindWrites<TWriter, TName>.For(this, type, SourceKinds.Find(type)!).One();
            scope.Made[(type, named)] = method;
            return method;
        }

        // Before the plan is made: the plan may lead back to this type.
        method = WriterMethod.Create(delegateType);
        scope.Made[(type, named)] = method;
        WritePlan plan = new WritePlanner<TWriter, TName>(this, scope).Plan(type, named);
        method.Plan = plan;
        method.Set(PlanEmitter.Write(plan, typeof(TWriter), typeof(TName), this, _target.MaxDepth));
        return method;
    }

    /// <summary>The depth of a collection whose elements are the outermost items: one before theirs, which is 0.</summary>
    private const int Around = -1;

    /// <summary>The class of an item declared as an object, which is what it is written as.</summary>
    private static Type ClassOf(object item)
        => item.GetType() == typeof(object) ? throw new InvalidOperationException("A plain Object holds nothing to write.") : item.GetType();

    /// <summary>The method for an item declared as an object: it writes the item as the class it turns out to have.</summary>
    private WriterMethod ByClass()
    {
        WriterMethod method = WriterMethod.Create(typeof(Action<object, TWriter, int>));
        method.Set((Action<object, TWriter, int>)WriteElement);
        return method;
    }

    /// <summary>
    /// The method that writes a <typeparamref name="TSource"/> without a name, with the form of it that
    /// starts a write: made once for the method, so the same each time.
    /// </summary>
    public WriteStart<TSource, TWriter> Start<TSource>()
    {
        WriterMethod<Action<TSource, TWriter, int>> method = (WriterMethod<Action<TSource, TWriter, int>>)Method(typeof(TSource), named: false);

        if (method.Start is not { } start)
        {
            // Two threads may each make one: the first that is kept is the one both give.
            object made = new WriteStart<TSource, TWriter>(method.Method!);
            start = Interlocked.CompareExchange(ref method.Start, made, null) ?? made;
        }

        return (WriteStart<TSource, TWriter>)start;
    }

    /// <summary>
    /// The method that writes every item a <typeparamref name="TSource"/>
    /// holds, as a collection without a name, and gives how many there were: made once, and kept.
    /// It starts a write: what it calls is at depth 0.
    /// </summary>
    /// <exception cref="InvalidOperationException">The source is one item.</exception>
    public Func<TSource, TWriter, long> Many<TSource>()
    {
        if (_many.TryGetValue(typeof(TSource), out Delegate? made))
        {
            return (Func<TSource, TWriter, long>)made;
        }

        lock (_gate)
        {
            if (_many.TryGetValue(typeof(TSource), out made))
            {
                return (Func<TSource, TWriter, long>)made;
            }

            Writes.Fix();
            Func<TSource, TWriter, long> many = MakeMany<TSource>();
            _many[typeof(TSource)] = many;
            return many;
        }
    }

    /// <summary>
    /// For a source of a kind that holds many (a reader, a table, the items of a source), the method of the kind
    /// that writes its items with a call after each: made once, and kept. Null for any other type.
    /// </summary>
    public WriteAwaited<TSource, TWriter>? KindAwaited<TSource>()
    {
        if (!_manyAwaited.TryGetValue(typeof(TSource), out Delegate? made))
        {
            Writes.Fix();
            made = !IsSource(typeof(TSource)) && SourceKinds.Find(typeof(TSource)) is { } kind ? kind.WriteManyAsync<TSource, TWriter, TName>(this) : null;
            made = _manyAwaited.GetOrAdd(typeof(TSource), made);
        }

        return (WriteAwaited<TSource, TWriter>?)made;
    }

    private Func<TSource, TWriter, long> MakeMany<TSource>()
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            Func<object, TWriter, long> byClass = (value, writer) => RuntimeOf(value).All(value, writer);
            return (Func<TSource, TWriter, long>)(object)byClass;
        }

        if (!IsSource(type) && SourceKinds.Find(type) is { } kind)
        {
            return kind.WriteMany<TSource, TWriter, TName>(this) ?? throw WriteKinds.OneItem(kind.Name);
        }

        if (Routes.NoSequence(type) is { } refused)
        {
            throw refused;
        }

        if (!Routes.IsSequence(type))
        {
            throw WriteKinds.OneItem($"a {type.Name}");
        }

        if (CollectionMaps.ElementType(type) is not { } element)
        {
            // A sequence that does not say what it holds: each element as the class it is.
            Func<IEnumerable, TWriter, long> each = (items, writer) =>
            {
                BeginItems(writer);
                long count = 0;

                foreach (object? item in items)
                {
                    WriteElement(item, writer, 0);
                    count++;
                }

                EndItems(writer);
                return count;
            };

            return (Func<TSource, TWriter, long>)(object)each;
        }

        // Elements of a kind are usually of one shape; the kind remembers it for the length of the call.
        string method = element != typeof(object) && !IsSource(element) && SourceKinds.Find(element) is not null ? nameof(OfKind) : nameof(Counted);

        try
        {
            return (Func<TSource, TWriter, long>)typeof(WriteTable<TWriter, TName>).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
                .MakeGenericMethod(type, element).Invoke(this, null)!;
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException != null)
        {
            // What the planning of the type refuses is let through as it is, not as the wrapper of a reflected call.
            ExceptionDispatchInfo.Capture(wrapped.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// A sequence through the method compiled for its type, and how many elements it held: counted
    /// without a second enumeration where the sequence knows its count, else as its elements pass.
    /// The sequence is what is around the items and no level of theirs: its method is given the depth
    /// before the outermost, so that each item is at depth 0, as an item written one at a time is.
    /// </summary>
    private Func<TSource, TWriter, long> Counted<TSource, TElement>() where TSource : IEnumerable<TElement>
    {
        Action<TSource, TWriter, int> write = ((WriterMethod<Action<TSource, TWriter, int>>)Method(typeof(TSource), named: false)).Method!;
        Action<IEnumerable<TElement>, TWriter, int>? passing = null;

        return (items, writer) =>
        {
            if (items.TryGetNonEnumeratedCount(out int count))
            {
                write(items, writer, Around);
                return count;
            }

            passing ??= ((WriterMethod<Action<IEnumerable<TElement>, TWriter, int>>)Method(typeof(IEnumerable<TElement>), named: false)).Method!;
            CountingSequence<TElement> counted = new(items);
            passing(counted, writer, Around);
            return counted.Count;
        };
    }

    /// <summary>Every element of a sequence whose elements are of a kind, each written by the kind's method for the call.</summary>
    private Func<TSource, TWriter, long> OfKind<TSource, TElement>() where TSource : IEnumerable<TElement>
    {
        SourceKind kind = SourceKinds.Find(typeof(TElement))!;

        return (items, writer) =>
        {
            Action<TElement, TWriter, int> write = kind.WriteSession<TElement, TWriter, TName>(this) ?? throw WriteKinds.HoldsMany(kind.Name);
            BeginItems(writer);
            long count = 0;

            switch (items)
            {
                case List<TElement> list:
                    foreach (TElement item in CollectionsMarshal.AsSpan(list))
                    {
                        write(item, writer, 0);
                    }

                    count = list.Count;
                    break;

                case TElement[] array:
                    foreach (TElement item in array)
                    {
                        write(item, writer, 0);
                    }

                    count = array.Length;
                    break;

                default:
                    foreach (TElement item in items)
                    {
                        write(item, writer, 0);
                        count++;
                    }

                    break;
            }

            EndItems(writer);
            return count;
        };
    }

    /// <summary>
    /// For items of a kind (rows, records), the kind's method for the length of one call, which remembers
    /// the last shape; null for any other type.
    /// </summary>
    public Action<T, TWriter, int>? Session<T>()
        => typeof(T) != typeof(object) && !IsSource(typeof(T)) && SourceKinds.Find(typeof(T)) is { } kind
            ? kind.WriteSession<T, TWriter, TName>(this)
            : null;

    /// <summary>
    /// The method for the shape <paramref name="sample"/> has, looked up once, with the form of it that
    /// starts a write. For a type that says what it holds the sample is not looked at.
    /// </summary>
    public WriteStart<TSource, TWriter> ForSample<TSource>(TSource sample)
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            ArgumentNullException.ThrowIfNull(sample);
            return (WriteStart<TSource, TWriter>)(object)new WriteStart<object, TWriter>(RuntimeOf(sample).For(sample));
        }

        if (!IsSource(type) && SourceKinds.Find(type) is { } kind)
        {
            ArgumentNullException.ThrowIfNull(sample);
            Writes.Fix();
            return kind.WriteFor<TSource, TWriter, TName>(this, sample);
        }

        return Start<TSource>();
    }

    /// <summary>What is written for the shape <paramref name="sample"/> has.</summary>
    public WritePlan PlanOf<TSource>(TSource sample)
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            ArgumentNullException.ThrowIfNull(sample);
            return RuntimeOf(sample).Plan(sample);
        }

        if (!IsSource(type) && SourceKinds.Find(type) is { } kind)
        {
            ArgumentNullException.ThrowIfNull(sample);
            Writes.Fix();
            return kind.WritePlanFor<TSource, TWriter, TName>(this, sample);
        }

        return Method(type, named: false).Plan!;
    }

    /// <summary>
    /// The names of the rows <paramref name="source"/> gives, as the source has them, where they are known
    /// before a row is read; null where they are not.
    /// </summary>
    public IReadOnlyList<string>? RowNames<TSource>(TSource source)
        => SourceKinds.Find(source!.GetType()) is { } kind && !kind.HasShape(source) ? null : PlanOf(source).RowNames;

    /// <summary>As <see cref="RowNames{TSource}(TSource)"/>, for items declared as <paramref name="type"/> that come later.</summary>
    public IReadOnlyList<string>? RowNames(Type type) => NeedsSample(type) ? null : Method(type, named: false).Plan?.RowNames;

    /// <summary>The writer for values of <paramref name="type"/>, a class that is only known when a value is met.</summary>
    public RuntimeWriter<TWriter, TName> Runtime(Type type)
        => _runtime.TryGetValue(type, out RuntimeWriter<TWriter, TName>? writer)
            ? writer
            : _runtime.GetOrAdd(type, made => (RuntimeWriter<TWriter, TName>)Activator.CreateInstance(
                typeof(RuntimeWriter<,,>).MakeGenericType(typeof(TWriter), typeof(TName), made), this)!);

    /// <summary>The writer for the class of an item declared as an object.</summary>
    /// <exception cref="InvalidOperationException">The item is a plain object.</exception>
    public RuntimeWriter<TWriter, TName> RuntimeOf(object item) => Runtime(ClassOf(item));

    /// <summary>Writes a value that is declared as an object, under a name, as the class it is, at <paramref name="depth"/>.</summary>
    public void WriteNamed(object? value, TWriter writer, TName name, int depth)
    {
        if (value is null or DBNull || value.GetType() == typeof(object))
        {
            Writes.PutNull?.Invoke(writer, name);
            return;
        }

        Runtime(value.GetType()).Named(value, writer, name, depth);
    }

    /// <summary>
    /// As <see cref="WriteNamed"/>, for the value of a member of an object: a
    /// null is left out where the target does not write nulls under member names.
    /// </summary>
    public void WriteMember(object? value, TWriter writer, TName name, int depth)
    {
        if (value is null or DBNull || value.GetType() == typeof(object))
        {
            if (Writes.NullMembers)
            {
                Writes.PutNull?.Invoke(writer, name);
            }

            return;
        }

        Runtime(value.GetType()).Named(value, writer, name, depth);
    }

    /// <summary>Writes a value that is declared as an object, without a name, as the class it is, at <paramref name="depth"/>.</summary>
    public void WriteElement(object? value, TWriter writer, int depth)
    {
        if (value is null or DBNull || value.GetType() == typeof(object))
        {
            Writes.PutNullElement?.Invoke(writer);
            return;
        }

        Runtime(value.GetType()).Element(value, writer, depth);
    }
}
