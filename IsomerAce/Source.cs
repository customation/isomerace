using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace IsomerAce;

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
    private volatile (Type From, Func<Type, Delegate?> Conversion)[] _opens = [];
    private readonly Lock _writesGate = new();
    private readonly ConditionalWeakTable<object, Delegate> _writes = new();
    private readonly ConcurrentDictionary<Type, Delegate> _roots = new();
    private readonly ConcurrentDictionary<Type, Delegate> _elements = new();
    private readonly bool _includes;
    private readonly bool _namesOf;

    /// <summary>Which of <see cref="IsNull"/>, <see cref="NotAnObject"/>, <see cref="Includes"/> and <see cref="NamesOf"/> each class derived from this one overrides.</summary>
    private static readonly ConcurrentDictionary<Type, (bool IsNull, bool NotAnObject, bool Includes, bool NamesOf)> Overrides = new();

    /// <summary>For derived classes.</summary>
    protected Source()
    {
        (bool isNull, bool notAnObject, bool includes, bool namesOf) = Overrides.GetOrAdd(GetType(), static type => (
            Overridden(type, nameof(IsNull), typeof(TItem)),
            Overridden(type, nameof(NotAnObject), typeof(TItem)),
            Overridden(type, nameof(Includes), typeof(MemberInfo)),
            Overridden(type, nameof(NamesOf), typeof(MemberInfo), typeof(IReadOnlyList<string>))));

        (TestsNull, RefusesItems, NamesMembers) = (isNull, notAnObject, includes || namesOf);
        _includes = includes;
        _namesOf = namesOf;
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
    protected abstract SourceValue<TItem>? Find(IReadOnlyList<string> names);

    /// <summary>
    /// Every value name in the source's order, for targets filled by position
    /// (tuples, a single value); null when the names are not known before an
    /// item is read.
    /// </summary>
    protected virtual IReadOnlyList<string>? Names => null;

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
    /// Registers a conversion from a value of exactly <typeparamref name="TFrom"/>
    /// to types that are not known when the source is written (every enum, a
    /// dictionary of any value type). Call it in the constructor. When a member
    /// wants a type <c>W</c> and no <see cref="Convert{TFrom, T}"/> is registered
    /// for <typeparamref name="TFrom"/> and <c>W</c>, <paramref name="conversion"/>
    /// is asked with <c>W</c>: it returns a <c>Func&lt;TFrom, W&gt;</c>, or null
    /// when it does not convert to <c>W</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where more than one is registered for <typeparamref name="TFrom"/>, each
    /// is asked in the order of registration, and the first that returns a
    /// delegate is used. The question is asked while a method is compiled, once
    /// for each value type and wanted type in each method compiled (a nested
    /// type has a method of its own, so it may be asked again there), never for
    /// each item. What it returns is called as any other conversion is. The wanted
    /// type is not <see cref="Nullable{T}"/>.
    /// </para>
    /// <para>
    /// The answer takes the place of what the engine would do for <c>W</c> after
    /// an exact conversion: a source that answers for a collection or an object
    /// reads that type itself. Give the same delegate for the same type each
    /// time, so that two descriptions of one value stay equal.
    /// </para>
    /// </remarks>
    /// <param name="conversion">Gives the conversion to a wanted type, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="conversion"/> is null.</exception>
    protected void Convert<TFrom>(Func<Type, Delegate?> conversion)
    {
        ArgumentNullException.ThrowIfNull(conversion);

        lock (_gate)
        {
            _opens = [.. _opens, (typeof(TFrom), conversion)];
        }
    }

    /// <summary>
    /// Whether an item stands for nothing. The default: a null reference. A
    /// source whose items are structs, or whose library has a null object of its
    /// own, says here which item is null.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where the engine would ask whether an item is a null reference it asks
    /// this instead: at the start of the compiled method for a target, of a fill
    /// and of a fold, and so for a nested object and for an element of a
    /// collection. A null item gives <c>default</c> where the wanted type has a
    /// null (a reference type, or <see cref="Nullable{T}"/>); filling an existing
    /// object from it leaves the object alone. Where the wanted type has no null
    /// (a number, a struct) the item is read as any other, so that the source's
    /// own read or conversion says what is wrong with it. The same holds for the
    /// value of a member: where the member's type has a null, an item that is null
    /// is no value, and the member is left as the constructor made it.
    /// </para>
    /// <para>
    /// A null reference is a null item whatever this says, and is never passed
    /// to it. Asked for each item that is read, and only by a source that overrides
    /// it: for one that does not, nothing is emitted. Asked too for an item that is
    /// written through a target (<see cref="Write{TWriter, TName}"/>,
    /// <see cref="WriteAll{TWriter, TName}"/>, <see cref="For{TWriter, TName}"/>): a
    /// null item is written as a null reference is, with the target's null put for
    /// an element, and the one for a root. It must not throw.
    /// </para>
    /// </remarks>
    /// <param name="item">The item.</param>
    protected virtual bool IsNull(TItem item) => item is null;

    /// <summary>
    /// What is wrong with reading the item value by value, in words; null when
    /// nothing is. The default: null. A number where an object is wanted is the
    /// kind of thing it says.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked after <see cref="IsNull"/>, at the start of every compiled method
    /// that builds an object from the values of an item: the root of
    /// <see cref="Map{TTarget}(TItem)"/>, a member that is an object, an element
    /// of a collection of objects, a fill, a fold. A text means the item is
    /// refused and nothing is read from it. The refusal is reported through
    /// <see cref="Failed"/> like any failed read: for a member, an element of a
    /// collection member, with the value and the member named; for the root as
    /// "Order could not be read" and the text. It is reported once. A struct
    /// without settable members is refused the same way.
    /// </para>
    /// <para>
    /// Asked for each item, and only by a source that overrides it: for one that
    /// does not, nothing is emitted. It must not throw.
    /// </para>
    /// </remarks>
    /// <param name="item">The item.</param>
    protected virtual string? NotAnObject(TItem item) => null;

    /// <summary>
    /// Whether a member of a target is read from this source. The default: true.
    /// A source whose format has attributes of its own for leaving a member out
    /// (<c>[JsonIgnore]</c>) says so here.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked when a method is compiled, never for an item, and only by a source that
    /// overrides it or <see cref="NamesOf"/>: for one that overrides neither, the engine
    /// reads every member it would read. It is asked for each property or field that
    /// would be read: one that is set, one that is passed to a constructor parameter of
    /// the same name, a nested object, a collection member, a member that makes up a
    /// key. False means the member is not read from this source at all; a constructor
    /// parameter that matches it counts as missing, and gets the default it declares; one
    /// that declares none cannot be filled, so that constructor is not used. A constructor
    /// parameter that matches no member is not asked about. The answer takes effect for the methods of this source only: what the
    /// engine keeps for the target type, and what other sources see, stay as they are.
    /// </para>
    /// </remarks>
    /// <param name="member">The property or field of the target type.</param>
    protected virtual bool Includes(MemberInfo member) => true;

    /// <summary>
    /// The names a member is looked for under, best first. The default: the names the
    /// engine has for it, which are the member's own name and those its
    /// <see cref="SourceNameAttribute"/> attributes give.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked when a method is compiled, never for an item, and only by a source that
    /// overrides it or <see cref="Includes"/>. It is asked after <see cref="Includes"/>
    /// has said yes, for the same members, and the value is looked for under what it
    /// returns, in that order, with the prefix of a nested object or of a collection's
    /// element in front as it is for the engine's own names. An empty list is the same
    /// as <see cref="Includes"/> saying no. For a nested object that is built from values
    /// with a prefix, <paramref name="names"/> holds the member's own name only, which is
    /// all the engine looks for there. A constructor parameter that matches no member
    /// keeps its own name and is not asked about.
    /// </para>
    /// </remarks>
    /// <param name="member">The property or field of the target type.</param>
    /// <param name="names">The names the engine has for it, best first.</param>
    protected virtual IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names) => names;

    /// <summary>
    /// What to throw when reading a value fails. The default is a
    /// <see cref="DataException"/> whose message is <paramref name="what"/>, a colon and the
    /// error's message, with the error as its inner exception.
    /// </summary>
    /// <param name="error">What was thrown.</param>
    /// <param name="what">What was being done: "Field 'Born' at 36 could not be read into Person.Born (DateOnly)".</param>
    protected virtual Exception Failed(Exception error, string what)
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

    /// <summary>Maps one item. A null item (see <see cref="IsNull"/>) gives <c>default(TTarget)</c>.</summary>
    /// <param name="item">The item to map.</param>
    /// <exception cref="InvalidOperationException">The target cannot be built from the source.</exception>
    public TTarget Map<TTarget>(TItem item) => For<TTarget>()(item);

    /// <summary>
    /// Sets the members of an existing <paramref name="target"/> from
    /// <paramref name="item"/>, and returns the target.
    /// </summary>
    /// <param name="item">The item to map; a null item (see <see cref="IsNull"/>) leaves the target as it is.</param>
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
    {
        if (RefusesItems)
        {
            return Rooted<TTarget>();
        }

        return _creates.TryGetValue(typeof(TTarget), out Delegate? made) ? (Func<TItem, TTarget>)made : Create<TTarget>(new CompileScope());
    }

    /// <summary>
    /// The method as the root of a mapping sees it, for a source that refuses
    /// items: a refusal is then reported here, since no method around it
    /// can name a member. The method a nested object is read by lets it pass.
    /// </summary>
    private Func<TItem, TTarget> Rooted<TTarget>()
    {
        if (_roots.TryGetValue(typeof(TTarget), out Delegate? made))
        {
            return (Func<TItem, TTarget>)made;
        }

        Func<TItem, TTarget> inner = _creates.TryGetValue(typeof(TTarget), out made) ? (Func<TItem, TTarget>)made : Create<TTarget>(new CompileScope());

        return (Func<TItem, TTarget>)_roots.GetOrAdd(typeof(TTarget), UserReports.Guard(this, inner));
    }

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

    /// <summary>Whether this class overrides <see cref="IsNull"/>.</summary>
    internal bool TestsNull { get; }

    /// <summary>Whether this class overrides <see cref="NotAnObject"/>.</summary>
    internal bool RefusesItems { get; }

    /// <summary><see cref="IsNull"/>, for the compiled methods.</summary>
    internal bool ItemIsNull(TItem item) => IsNull(item);

    /// <summary><see cref="NotAnObject"/>, for the compiled methods.</summary>
    internal string? ItemRefusal(TItem item) => NotAnObject(item);

    /// <summary>Whether this class overrides <see cref="Includes"/> or <see cref="NamesOf"/>.</summary>
    internal bool NamesMembers { get; }

    /// <summary>
    /// The names a member is looked for under, as <see cref="Includes"/> and <see cref="NamesOf"/>
    /// say: none when the member is left out.
    /// </summary>
    /// <param name="member">The property or field.</param>
    /// <param name="names">The names the engine has for it.</param>
    internal string[] MemberNames(MemberInfo member, string[] names)
    {
        if (_includes && !Includes(member))
        {
            return [];
        }

        return _namesOf ? NamesOf(member, names) is { } given ? [.. given] : [] : names;
    }

    private static bool Overridden(Type type, string name, params Type[] parameters)
    {
        for (Type? current = type; current != null && current != typeof(Source<TItem>); current = current.BaseType)
        {
            MethodInfo? declared = current.GetMethod(
                name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, parameters, null);

            if (declared is { IsVirtual: true } && declared.GetBaseDefinition().DeclaringType == typeof(Source<TItem>))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary><see cref="Find"/>, for the engine: the method itself is the source's own.</summary>
    internal SourceValue<TItem>? FindValue(IReadOnlyList<string> names) => Find(names);

    /// <summary><see cref="Names"/>, for the engine.</summary>
    internal IReadOnlyList<string>? ValueNames => Names;

    /// <summary>The conversions registered with <see cref="Convert{TFrom, T}"/>, in the order they were registered.</summary>
    internal IReadOnlyList<(Type From, Type To, Delegate Function)> Converts => _converts;

    /// <summary>The conversions registered with <see cref="Convert{TFrom}(Func{Type, Delegate})"/>, in the order they were registered.</summary>
    internal IReadOnlyList<(Type From, Func<Type, Delegate?> Conversion)> OpenConverts => _opens;

    /// <summary>The source as the engine reads it for one compilation.</summary>
    /// <param name="scope">The types being compiled further out, for a source reached from a compilation.</param>
    internal UserSource<TItem> Begin(CompileScope scope) => new(this, scope);

    /// <summary>
    /// The method that creates a <typeparamref name="TTarget"/> that is a single value, for the elements of
    /// a collection: it does not report a failure, so that the collection can name the element by its place.
    /// Compiled if it is not yet.
    /// </summary>
    /// <param name="scope">The types being compiled further out.</param>
    internal Func<TItem, TTarget> CreateElement<TTarget>(CompileScope scope)
    {
        if (_elements.TryGetValue(typeof(TTarget), out Delegate? made))
        {
            return (Func<TItem, TTarget>)made;
        }

        lock (_gate)
        {
            if (_elements.TryGetValue(typeof(TTarget), out made))
            {
                return (Func<TItem, TTarget>)made;
            }

            Func<TItem, TTarget> map = PlanEmitter.Create<TItem, TTarget>(new UserSource<TItem>(this, scope, reports: false), MapOptions.None).Map;
            _elements[typeof(TTarget)] = map;
            return map;
        }
    }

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
