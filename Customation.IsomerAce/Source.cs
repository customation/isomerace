using System.Collections.Concurrent;
using System.Data;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Customation.IsomerAce;

/// <summary>Reads one value from an item, or says it is not there.</summary>
/// <param name="item">The item to read from.</param>
/// <param name="value">The value, when there is one.</param>
/// <returns>Whether the item has the value.</returns>
public delegate bool TryRead<TItem, T>(TItem item, out T value);

/// <summary>As <see cref="TryRead{TItem, T}"/>, with an argument fixed when the value is described (a key, an offset).</summary>
/// <param name="item">The item to read from.</param>
/// <param name="argument">What was given when the value was described.</param>
/// <param name="value">The value, when there is one.</param>
/// <returns>Whether the item has the value.</returns>
public delegate bool TryRead<TItem, TArgument, T>(TItem item, TArgument argument, out T value);

/// <summary>
/// A kind of item the engine can map from: says which values an item has and
/// how each is read. The engine does the rest: it decides what a target is
/// built from, converts values to the types its members have, and writes the
/// method that does it.
/// </summary>
/// <remarks>
/// <para>
/// A value is described once, when a method is compiled, with
/// <see cref="Of{T}"/> or <see cref="Try{T}"/>. The engine then calls what the
/// description holds for every item. A static method, or a method of an
/// object, is called directly; any other delegate is called through
/// <c>Invoke</c>. Where an argument is given with a read, a <c>static</c>
/// lambda makes two descriptions of one value equal, which the engine relies on.
/// </para>
/// <para>
/// A value that is missing leaves its member as the constructor made it. An
/// exception thrown while a value is read or converted is passed to
/// <see cref="Failed"/>. A method is compiled for each target type on first
/// use and kept in the instance; for a loop of one's own, take it from
/// <see cref="For{TTarget}"/> once.
/// </para>
/// </remarks>
/// <typeparam name="TItem">What one item is: a line of text, a JSON element, a record.</typeparam>
public abstract class Source<TItem> : IUserFailures
{
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<Type, Delegate> _creates = new();
    private readonly ConcurrentDictionary<Type, Delegate> _fills = new();
    private static readonly object NoFold = new();
    private readonly ConcurrentDictionary<Type, object> _folds = new();
    private volatile (Type From, Type To, Delegate Function)[] _converts = [];
    private readonly Lock _writesGate = new();
    private readonly ConditionalWeakTable<object, Delegate> _writes = new();

    /// <summary>For derived classes.</summary>
    protected Source()
    {
    }

    /// <summary>
    /// What the values are, for messages: "the line's fields". Default: "the
    /// values of" the item's type.
    /// </summary>
    public virtual string Description => $"the values of {typeof(TItem).Name}";

    /// <summary>
    /// Whether a value can be read only once and the values only in
    /// <see cref="SourceValue{TItem}.At"/> order.
    /// </summary>
    public virtual bool ReadsInOrder => false;

    /// <summary>
    /// Whether many items can fold into fewer objects: where the item has
    /// <c>LinesId</c>, <c>Lines</c> is a collection with one element per item,
    /// and items with the same key are one object.
    /// </summary>
    public virtual bool Folds => false;

    /// <summary>
    /// Whether <c>Customer</c> may be built from <c>CustomerName</c> and
    /// <c>CustomerId</c>. False for a source whose <see cref="Find"/> has a
    /// value for every name.
    /// </summary>
    public virtual bool PrefixedValues => true;

    /// <summary>
    /// The value the first usable one of <paramref name="names"/> refers to,
    /// or null. The names are the member's name and its aliases, with the
    /// prefix in front for nested objects and collection elements.
    /// </summary>
    /// <remarks>
    /// Called while a method is compiled, never for each item. Two calls that
    /// describe the same read must give equal values.
    /// </remarks>
    /// <param name="names">The names to try, best first.</param>
    protected internal abstract SourceValue<TItem>? Find(IReadOnlyList<string> names);

    /// <summary>
    /// Every value name in the source's order, for targets filled by position
    /// (tuples, a single value); null when the names are not known before an
    /// item is read.
    /// </summary>
    protected internal virtual IReadOnlyList<string>? Names => null;

    /// <summary>
    /// Registers how a value this source reads becomes another type (a
    /// <c>JsonElement</c> an int). Call it in the constructor. The engine
    /// uses a conversion for a value of exactly <typeparamref name="TFrom"/>.
    /// </summary>
    /// <param name="convert">The conversion.</param>
    /// <exception cref="ArgumentNullException"><paramref name="convert"/> is null.</exception>
    protected void Convert<TFrom, T>(Func<TFrom, T> convert)
    {
        ArgumentNullException.ThrowIfNull(convert);

        lock (_gate)
        {
            _converts = [.. _converts, (typeof(TFrom), typeof(T), convert)];
        }
    }

    /// <summary>
    /// What to throw when reading a value fails. The default is a
    /// <see cref="DataException"/> whose message is <paramref name="what"/>, a colon and the
    /// error's message, with the error as its inner exception.
    /// </summary>
    /// <param name="error">What was thrown.</param>
    /// <param name="what">What was being done: "Field 'Born' at 36 could not be read into Person.Born (DateOnly)".</param>
    protected internal virtual Exception Failed(Exception error, string what)
        => new DataException($"{what}: {error.Message}", error);

    Exception IUserFailures.Failed(Exception error, string what) => Failed(error, what);

    /// <summary>
    /// A value read by a function of the item. A read that gives a null
    /// reference is a missing value.
    /// </summary>
    /// <param name="read">Reads the value.</param>
    /// <param name="description">The value in words, to start an error message with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> or <paramref name="description"/> is null.</exception>
    protected static SourceValue<TItem> Of<T>(Func<TItem, T> read, string description)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(description);
        return new SourceValue<TItem>(description, typeof(T), SourceValue<TItem>.ReadKind.Of, new ValueRead(read, typeof(T), null));
    }

    /// <summary>
    /// A value read by a function of the item and an argument. Make the
    /// function a <c>static</c> lambda or a method group: two descriptions of
    /// one value are then equal, as the engine needs them to be, and the
    /// engine calls the method itself where it can.
    /// </summary>
    /// <param name="read">Reads the value.</param>
    /// <param name="argument">What <paramref name="read"/> is given besides the item.</param>
    /// <param name="description">The value in words, to start an error message with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> or <paramref name="description"/> is null.</exception>
    protected static SourceValue<TItem> Of<TArgument, T>(Func<TItem, TArgument, T> read, TArgument argument, string description)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(description);
        return new SourceValue<TItem>(
            description, typeof(T), SourceValue<TItem>.ReadKind.Of, new ValueRead(read, typeof(T), new ValueArgument<TArgument>(argument)));
    }

    /// <summary>
    /// A value that an item may not have. When <paramref name="read"/> says
    /// there is none, or gives a null reference, the value is missing.
    /// </summary>
    /// <param name="read">Reads the value.</param>
    /// <param name="description">The value in words, to start an error message with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> or <paramref name="description"/> is null.</exception>
    protected static SourceValue<TItem> Try<T>(TryRead<TItem, T> read, string description)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(description);
        return new SourceValue<TItem>(description, typeof(T), SourceValue<TItem>.ReadKind.Try, new ValueRead(read, typeof(T), null));
    }

    /// <summary>
    /// As <see cref="Try{T}"/>, with an argument that is fixed when the value
    /// is described: the names to look for. Make the function a <c>static</c>
    /// lambda or a method group, and the argument one that compares by what
    /// it holds, so that two descriptions of one value are equal.
    /// </summary>
    /// <param name="read">Reads the value.</param>
    /// <param name="argument">What <paramref name="read"/> is given besides the item.</param>
    /// <param name="description">The value in words, to start an error message with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> or <paramref name="description"/> is null.</exception>
    protected static SourceValue<TItem> Try<TArgument, T>(TryRead<TItem, TArgument, T> read, TArgument argument, string description)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(description);
        return new SourceValue<TItem>(
            description, typeof(T), SourceValue<TItem>.ReadKind.Try, new ValueRead(read, typeof(T), new ValueArgument<TArgument>(argument)));
    }

    /// <summary>Maps one item. A null item gives <c>default(TTarget)</c>.</summary>
    /// <param name="item">The item to map.</param>
    /// <exception cref="InvalidOperationException">The target cannot be built from the source.</exception>
    public TTarget Map<TTarget>(TItem item) => For<TTarget>()(item);

    /// <summary>
    /// Sets the members of an existing <paramref name="target"/> from
    /// <paramref name="item"/>, and returns the target.
    /// </summary>
    /// <param name="item">The item to map; null leaves the target as it is.</param>
    /// <param name="target">The object to set.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The target is not an object with members, or cannot be filled from the source.</exception>
    public TTarget Map<TTarget>(TItem item, TTarget target)
    {
        if (target is null)
        {
            throw new ArgumentNullException(nameof(target));
        }

        Filling<TTarget>()(item, target);
        return target;
    }

    /// <summary>
    /// Maps every item. Where the source <see cref="Folds"/> and the target
    /// collects from it, items with the same key give one target, in the order
    /// the keys first came.
    /// </summary>
    /// <param name="items">The items to map.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The target cannot be built from the source.</exception>
    public List<TTarget> MapAll<TTarget>(IEnumerable<TItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Folding<TTarget>() is { } fold ? CollectionMaps.Folded(items, fold) : CollectionMaps.Each(items, For<TTarget>());
    }

    /// <summary>
    /// As <see cref="MapAll{TTarget}"/>, handing each target out as soon as the
    /// items that belong to it have passed. Where the target is folded, the
    /// items of one target must come together: nothing but the target being
    /// made is held, and one key for each that was handed out.
    /// </summary>
    /// <remarks>
    /// The method is compiled when this is called; the items are read as the
    /// result is enumerated. A target is whole when it is handed out. An item
    /// that cannot be read comes after the target that its key finished.
    /// </remarks>
    /// <param name="items">The items to map.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The target cannot be built from the source; or, when enumerating, the
    /// items of a folded target do not come together.
    /// </exception>
    public IEnumerable<TTarget> Stream<TTarget>(IEnumerable<TItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Folding<TTarget>() is { } fold ? Streamed(items, fold) : Each(items, For<TTarget>());
    }

    /// <summary>
    /// The compiled method, for callers that map many items in a loop of
    /// their own. It is the one <see cref="Map{TTarget}(TItem)"/> uses.
    /// </summary>
    /// <exception cref="InvalidOperationException">The target cannot be built from the source.</exception>
    public Func<TItem, TTarget> For<TTarget>()
        => _creates.TryGetValue(typeof(TTarget), out Delegate? made) ? (Func<TItem, TTarget>)made : Create<TTarget>(new CompileScope());

    /// <summary>
    /// Writes one item to <paramref name="writer"/> through <paramref name="target"/>,
    /// read by this source. For a source that is not registered; an item
    /// of a registered source is written by <c>target.Write</c>.
    /// </summary>
    /// <param name="item">The item to write.</param>
    /// <param name="writer">What to write it to.</param>
    /// <param name="target">How values are written.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, or the source does not list its <see cref="Names"/>.</exception>
    public void Write<TWriter, TName>(TItem item, TWriter writer, Target<TWriter, TName> target) => For(target)(item, writer);

    /// <summary>
    /// Writes every item to <paramref name="writer"/> through <paramref name="target"/>,
    /// as a collection without a name, each read by this source.
    /// </summary>
    /// <param name="items">The items to write.</param>
    /// <param name="writer">What to write them to.</param>
    /// <param name="target">How values are written.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, or the source does not list its <see cref="Names"/>.</exception>
    public void WriteAll<TWriter, TName>(IEnumerable<TItem> items, TWriter writer, Target<TWriter, TName> target)
    {
        ArgumentNullException.ThrowIfNull(items);
        target.WriteItems(items, writer, For(target));
    }

    /// <summary>
    /// The compiled method that writes an item through <paramref name="target"/>,
    /// for callers that write many items in a loop of their own. It is the one
    /// <see cref="Write{TWriter, TName}"/> uses.
    /// </summary>
    /// <param name="target">How values are written.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, or the source does not list its <see cref="Names"/>.</exception>
    public Action<TItem, TWriter> For<TWriter, TName>(Target<TWriter, TName> target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (_writes.TryGetValue(target, out Delegate? made))
        {
            return (Action<TItem, TWriter>)made;
        }

        // Compiled outside the lock: it may take other locks, and two threads that compile it once each make equal methods.
        Action<TItem, TWriter> write = target.ForSource(this);

        lock (_writesGate)
        {
            if (_writes.TryGetValue(target, out made))
            {
                return (Action<TItem, TWriter>)made;
            }

            _writes.Add(target, write);
            return write;
        }
    }

    /// <summary>The conversions registered with <see cref="Convert{TFrom, T}"/>, in the order they were registered.</summary>
    internal IReadOnlyList<(Type From, Type To, Delegate Function)> Converts => _converts;

    /// <summary>The source as the engine reads it for one compilation.</summary>
    /// <param name="scope">The types being compiled further out, for a source reached from a compilation.</param>
    internal UserSource<TItem> Begin(CompileScope scope) => new(this, scope);

    /// <summary>The method that creates a <typeparamref name="TTarget"/>, compiled if it is not yet.</summary>
    /// <param name="scope">The types being compiled further out.</param>
    internal Func<TItem, TTarget> Create<TTarget>(CompileScope scope)
    {
        if (_creates.TryGetValue(typeof(TTarget), out Delegate? made))
        {
            return (Func<TItem, TTarget>)made;
        }

        lock (_gate)
        {
            if (_creates.TryGetValue(typeof(TTarget), out made))
            {
                return (Func<TItem, TTarget>)made;
            }

            if (scope.TryGet(typeof(TTarget), out made))
            {
                return (Func<TItem, TTarget>)made!;
            }

            scope.Enter(typeof(TTarget));
            bool compiled = false;

            try
            {
                Func<TItem, TTarget> map = PlanEmitter.Create<TItem, TTarget>(Begin(scope), MapOptions.None).Map;
                scope.Add(typeof(TTarget), map);
                compiled = true;
                return map;
            }
            finally
            {
                scope.Leave(typeof(TTarget));

                // Kept only when the outermost method is made: a method that refers to one that failed is not.
                if (scope.Done)
                {
                    IReadOnlyList<KeyValuePair<Type, Delegate>> methods = scope.TakeMade();

                    if (compiled)
                    {
                        foreach ((Type target, Delegate method) in methods)
                        {
                            _creates[target] = method;
                        }
                    }
                }
            }
        }
    }

    /// <summary>The fold that collects a <typeparamref name="TTarget"/> from many items, compiled if it is not yet; null when it collects nothing.</summary>
    private CompiledFold<TItem, TTarget>? Folding<TTarget>()
    {
        if (!Folds)
        {
            return null;
        }

        if (_folds.TryGetValue(typeof(TTarget), out object? made))
        {
            return made as CompiledFold<TItem, TTarget>;
        }

        lock (_gate)
        {
            if (_folds.TryGetValue(typeof(TTarget), out made))
            {
                return made as CompiledFold<TItem, TTarget>;
            }

            CompiledFold<TItem, TTarget>? fold = PlanEmitter.Fold<TItem, TTarget>(Begin(new CompileScope()), MapOptions.None);
            _folds[typeof(TTarget)] = fold ?? NoFold;
            return fold;
        }
    }

    private static IEnumerable<TTarget> Each<TTarget>(IEnumerable<TItem> items, Func<TItem, TTarget> map)
    {
        foreach (TItem item in items)
        {
            yield return map(item);
        }
    }

    /// <summary>
    /// The targets of a fold as the items come: each is handed out when the
    /// first item of the next key has been taken, the last when the items end.
    /// </summary>
    private static IEnumerable<TTarget> Streamed<TTarget>(IEnumerable<TItem> items, CompiledFold<TItem, TTarget> fold)
    {
        object[] state = fold.BeginStream();
        FoldRoots<TTarget> roots = CompiledFold<TItem, TTarget>.Roots(state);
        Action<TItem, object[]> step = fold.Step;
        ExceptionDispatchInfo? failure = null;

        foreach (TItem item in items)
        {
            try
            {
                step(item, state);
            }
            catch (Exception error) when (roots.HasFinished)
            {
                // The item is bad, but the target that its key finished is whole: it goes out first.
                failure = ExceptionDispatchInfo.Capture(error);
            }

            if (roots.TryTake(out TTarget? finished))
            {
                yield return finished;
            }

            // Before another item is read, so that a failure of the read does not take its place.
            roots.Check();
            failure?.Throw();
        }

        if (roots.TakeLast(out TTarget? last))
        {
            yield return last;
        }
    }

    private Action<TItem, TTarget> Filling<TTarget>()
    {
        if (_fills.TryGetValue(typeof(TTarget), out Delegate? made))
        {
            return (Action<TItem, TTarget>)made;
        }

        lock (_gate)
        {
            if (_fills.TryGetValue(typeof(TTarget), out made))
            {
                return (Action<TItem, TTarget>)made;
            }

            Action<TItem, TTarget> fill = PlanEmitter.Fill<TItem, TTarget>(Begin(new CompileScope()), MapOptions.None);
            _fills[typeof(TTarget)] = fill;
            return fill;
        }
    }
}
