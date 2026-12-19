using System.Collections.Concurrent;
using System.Data;
using System.Reflection;

namespace IsomerAce;

/// <summary>
/// A source whose values are read through a reader, forward, in the order they arrive: a
/// token reader over text, a cursor over a binary format. Where a <see cref="Source{TItem}"/>
/// is asked for each value of an item in any order, a reader source meets the members of an
/// object as the reader reaches them, reads each once into a local of the compiled method, and
/// builds the object when the object is over.
/// </summary>
/// <remarks>
/// <para>
/// A reader source is written by saying what the reader can do, in delegates of the writer's
/// own types. The first is the shape of a read, a generic delegate type with one type
/// parameter, given to the constructor: <c>delegate T Read&lt;T&gt;(ref TReader reader)</c>. The
/// reader is passed by reference, so that it can be a class, a struct, or a ref struct such as
/// <c>Utf8JsonReader</c>, which cannot be a type argument of <see cref="Func{T, TResult}"/> on every
/// runtime this library runs on; that is why every registration takes a <see cref="Delegate"/>,
/// and checks its shape when it is made. Each of the following is registered in the constructor,
/// as <see cref="Source{TItem}.Convert{TFrom, T}(Func{TFrom, T})"/> is:
/// </para>
/// <list type="bullet">
/// <item><description><see cref="Value(Delegate)"/> and <see cref="Value(Func{Type, Delegate})"/>: how a single value is read.</description></item>
/// <item><description><see cref="Null"/> and <see cref="Skip"/>: whether the value is null, and passing over a value.</description></item>
/// <item><description><see cref="Members"/>, <see cref="Items"/> and <see cref="Entries"/>: how the members of an object, the elements of a list and the entries of a dictionary are met.</description></item>
/// </list>
/// <para>
/// <b>Where the reader stands.</b> This is the contract that a reader source implements, and the
/// engine relies on. A value read, <c>Null</c>, <c>Skip</c> and every <c>begin</c> are called with
/// the reader on the first token of a value. A value read and <c>Skip</c> return with the reader
/// on the last token of that value; for a value of one token, the same token. A <c>begin</c>
/// returns null when the value is what is wanted (an object for <see cref="Members"/> and
/// <see cref="Entries"/>, a list for <see cref="Items"/>) and leaves the reader where it is;
/// otherwise it returns the text that says why not, which is reported as <see cref="Source{TItem}.NotAnObject"/>
/// is. The <c>next</c> of <see cref="Members"/> moves on from where the reader is (the first token
/// of the object, or the last token of the value of the member before) to the next member that the
/// lookup has a name for, passing over those it has not; it returns the index of that name in the
/// list <see cref="Lookup"/> was given, with the reader on the first token of the member's value, or
/// -1 with the reader on the last token of the object. Its last argument is what it returned last for
/// this object, -1 at first: a source can use it to guess the next name. The <c>next</c> of
/// <see cref="Items"/> moves on from where the reader is (the first token of the list, where <c>begin</c>
/// left it, or the last token of the element before) and returns true with the reader on the first token
/// of the next element, or false with the reader on the last token of the list. The <c>next</c> of
/// <see cref="Entries"/> moves on from where the reader is (the first token of the object, or the last
/// token of the value of the entry before) and returns the key of the next entry with the reader on the
/// first token of its value, or null with the reader on the last token of the object. A null is a value
/// of one token: it is not passed over, so the reader is on the last token of it as it stands.
/// </para>
/// <para>
/// <b>What is built.</b> For each target type one method is compiled and bound to the delegate type
/// the source was given: for an object, the loop that reads the members that arrive, then the
/// body that constructs the object and assigns its members, as for any source. A null is a
/// missing value for every member; a member that arrives twice under the same name is read
/// again and the last one wins, and where a member has more than one name the best name wins
/// whichever arrives first. The methods are kept in the instance, and safe for use from many
/// threads. A target that needs something the source did not register is not built: see
/// <see cref="TryFor{TRead}"/>.
/// </para>
/// <para>
/// A failure is reported through <see cref="Failed"/> as for a <see cref="Source{TItem}"/>: the
/// value's description, the member that was being read, and the reason. A null target is
/// returned for a null value where the target type has a null; where it has none, the value is read
/// as any other and the read says what is wrong with it.
/// </para>
/// </remarks>
public abstract class ReaderSource : IUserFailures
{
    private readonly Type _read;
    private readonly Type _reader;
    private readonly Lock _gate = new();
    private readonly Dictionary<Type, Delegate> _values = [];
    private readonly List<Func<Type, Delegate?>> _opens = [];
    private readonly Dictionary<Type, Delegate?> _opened = [];
    private readonly ConcurrentDictionary<Type, Delegate> _creates = new();
    private readonly ConcurrentDictionary<Type, Delegate> _roots = new();
    private readonly bool _includes;
    private readonly bool _namesOf;
    private Delegate? _isNull;
    private Delegate? _skip;
    private Delegate? _membersBegin;
    private Delegate? _membersNext;
    private Delegate? _itemsBegin;
    private Delegate? _itemsNext;
    private Delegate? _entriesBegin;
    private Delegate? _entriesNext;

    /// <summary>Which of <see cref="Includes"/> and <see cref="NamesOf"/> each class derived from this one overrides.</summary>
    private static readonly ConcurrentDictionary<Type, (bool Includes, bool NamesOf)> Overrides = new();

    /// <summary>For derived classes.</summary>
    /// <param name="read">
    /// A generic delegate type definition of the caller's own, with one type parameter and the shape
    /// <c>delegate T Read&lt;T&gt;(ref TReader reader)</c>. The type of the reader is taken from it.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="read"/> is not a delegate type of that shape.</exception>
    protected ReaderSource(Type read)
    {
        ArgumentNullException.ThrowIfNull(read);

        string wanted = "a generic delegate type with one type parameter, as in 'delegate T Read<T>(ref TReader reader)'";

        if (!read.IsGenericTypeDefinition || !typeof(Delegate).IsAssignableFrom(read) || read.GetGenericArguments().Length != 1)
        {
            throw new ArgumentException($"{Routes.Name(read)} is not {wanted}.", nameof(read));
        }

        MethodInfo invoke = read.GetMethod("Invoke")!;
        ParameterInfo[] parameters = invoke.GetParameters();

        if (invoke.ReturnType != read.GetGenericArguments()[0]
            || parameters.Length != 1
            || !IsPlainReference(parameters[0])
            || parameters[0].ParameterType.GetElementType()!.ContainsGenericParameters)
        {
            throw new ArgumentException($"{Routes.Name(read)} is not {wanted}: it returns its type parameter and takes the reader by reference.", nameof(read));
        }

        _read = read;
        _reader = parameters[0].ParameterType.GetElementType()!;

        (_includes, _namesOf) = Overrides.GetOrAdd(GetType(), static type => (
            Overridden(type, nameof(Includes), typeof(MemberInfo)),
            Overridden(type, nameof(NamesOf), typeof(MemberInfo), typeof(IReadOnlyList<string>))));
    }

    /// <summary>
    /// What the values are, for messages: "the JSON". Default: "the values of" the reader's type.
    /// </summary>
    public virtual string Description => $"the values of {Routes.Name(_reader)}";

    /// <summary>
    /// Registers how a single value is read as <c>T</c>: a delegate of the type the constructor was given,
    /// closed over <c>T</c>. Call it in the constructor. A type that has a read is read as one value
    /// wherever it is met: as the target, as a member, as an element of a list or the value of an
    /// entry. A <see cref="Nullable{T}"/> of such a type is read with the read of <c>T</c>.
    /// </summary>
    /// <remarks>The reader is on the first token of the value, and is left on its last.</remarks>
    /// <param name="read">The read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="read"/> is not of the delegate type the constructor was given, or a read for that type is registered already.
    /// </exception>
    protected void Value(Delegate read)
    {
        ArgumentNullException.ThrowIfNull(read);
        Type type = read.GetType();

        if (!type.IsGenericType || type.GetGenericTypeDefinition() != _read)
        {
            throw new ArgumentException(
                $"Value takes a read of the shape {ReadShape()}, and this is a {Routes.Name(type)}.", nameof(read));
        }

        Type value = type.GetGenericArguments()[0];

        lock (_gate)
        {
            if (_values.ContainsKey(value))
            {
                throw new ArgumentException($"A read for {Routes.Name(value)} is registered already.", nameof(read));
            }

            _values[value] = read;
        }
    }

    /// <summary>
    /// Registers how single values are read as types that are not known when the source is written
    /// (every enum, a dictionary of any value type). Call it in the constructor. For a wanted type that
    /// has no read registered with <see cref="Value(Delegate)"/>, <paramref name="open"/> is asked with
    /// that type: it returns a read of the delegate type the constructor was given, closed over the
    /// wanted type, or null when it does not read that type.
    /// </summary>
    /// <remarks>
    /// Each registered function is asked in the order of registration, and the first that returns a
    /// delegate is used. The question is asked while a method is compiled, once for each wanted type in
    /// each instance, never while a value is read. The wanted type is not <see cref="Nullable{T}"/>.
    /// </remarks>
    /// <param name="open">Gives the read for a wanted type, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="open"/> is null.</exception>
    protected void Value(Func<Type, Delegate?> open)
    {
        ArgumentNullException.ThrowIfNull(open);

        lock (_gate)
        {
            _opens.Add(open);
        }
    }

    /// <summary>
    /// Registers the test for a null value: <c>bool (ref TReader)</c>, called with the reader on the
    /// first token of a value. Call it in the constructor. A null is a missing value for every member;
    /// the target is <c>default</c> where its type has a null. Needed for any target.
    /// </summary>
    /// <param name="isNull">The test.</param>
    /// <exception cref="ArgumentNullException"><paramref name="isNull"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="isNull"/> has another shape.</exception>
    /// <exception cref="InvalidOperationException">A test is registered already.</exception>
    protected void Null(Delegate isNull) => Register(ref _isNull, isNull, nameof(Null), typeof(bool), []);

    /// <summary>
    /// Registers the way to pass over a value: <c>void (ref TReader)</c>, called with the reader on the
    /// first token of the value, which is left on its last. Call it in the constructor. Needed for a member
    /// with more than one name, whose worse name arrives after a better one.
    /// </summary>
    /// <param name="skip">The way to pass over a value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="skip"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="skip"/> has another shape.</exception>
    /// <exception cref="InvalidOperationException">One is registered already.</exception>
    protected void Skip(Delegate skip) => Register(ref _skip, skip, nameof(Skip), typeof(void), []);

    /// <summary>
    /// Registers how the members of an object are met. Call it in the constructor. <paramref name="begin"/>
    /// is <c>string? (ref TReader)</c>: null when the value is an object, else why not. <paramref name="next"/>
    /// is <c>int (ref TReader, TNames names, int previous)</c>, where <c>TNames</c> is the class of what
    /// <see cref="Lookup"/> returns: the index of the next member that has a name in the lookup, or -1.
    /// Needed for any target that is an object.
    /// </summary>
    /// <param name="begin">Says whether the value is an object.</param>
    /// <param name="next">Moves on to the next member.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument has another shape.</exception>
    /// <exception cref="InvalidOperationException">Members are registered already.</exception>
    protected void Members(Delegate begin, Delegate next)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(next);
        Check(begin, nameof(Members) + " begin", typeof(string), []);
        Check(next, nameof(Members) + " next", typeof(int), [null, typeof(int)]);

        lock (_gate)
        {
            if (_membersBegin != null)
            {
                throw new InvalidOperationException("Members are registered already.");
            }

            _membersBegin = begin;
            _membersNext = next;
        }
    }

    /// <summary>
    /// Registers how the elements of a list are met. Call it in the constructor. <paramref name="begin"/> is
    /// <c>string? (ref TReader)</c>: null when the value is a list, else why not. <paramref name="next"/> is
    /// <c>bool (ref TReader)</c>: true with the reader on the first token of the next element, false with
    /// it on the last token of the list. Needed for any target that is a list, array or set.
    /// </summary>
    /// <param name="begin">Says whether the value is a list.</param>
    /// <param name="next">Moves on to the next element.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument has another shape.</exception>
    /// <exception cref="InvalidOperationException">Items are registered already.</exception>
    protected void Items(Delegate begin, Delegate next)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(next);
        Check(begin, nameof(Items) + " begin", typeof(string), []);
        Check(next, nameof(Items) + " next", typeof(bool), []);

        lock (_gate)
        {
            if (_itemsBegin != null)
            {
                throw new InvalidOperationException("Items are registered already.");
            }

            _itemsBegin = begin;
            _itemsNext = next;
        }
    }

    /// <summary>
    /// Registers how the entries of a dictionary with text keys are met. Call it in the constructor.
    /// <paramref name="begin"/> is <c>string? (ref TReader)</c>: null when the value is an object, else why not.
    /// <paramref name="next"/> is <c>string? (ref TReader)</c>: the key of the next entry with the reader on the
    /// first token of its value, or null with it on the last token of the object. Needed for any target
    /// that is a dictionary.
    /// </summary>
    /// <param name="begin">Says whether the value is an object.</param>
    /// <param name="next">Moves on to the next entry.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An argument has another shape.</exception>
    /// <exception cref="InvalidOperationException">Entries are registered already.</exception>
    protected void Entries(Delegate begin, Delegate next)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(next);
        Check(begin, nameof(Entries) + " begin", typeof(string), []);
        Check(next, nameof(Entries) + " next", typeof(string), []);

        lock (_gate)
        {
            if (_entriesBegin != null)
            {
                throw new InvalidOperationException("Entries are registered already.");
            }

            _entriesBegin = begin;
            _entriesNext = next;
        }
    }

    /// <summary>
    /// What <c>next</c> of <see cref="Members"/> is given as its names: the names the engine looks for in
    /// one object, in an order of its own. The index <c>next</c> returns is the place of a name in
    /// <paramref name="names"/>. The class of what is returned is the type of <c>next</c>'s second parameter.
    /// </summary>
    /// <remarks>Asked while a method is compiled, once for each object type, never for a value.</remarks>
    /// <param name="names">The names, each once.</param>
    protected abstract object Lookup(IReadOnlyList<string> names);

    /// <summary>
    /// The value in words, to start an error message with: "Property 'id'". Default: <c>Property 'id'</c>,
    /// and "The value" for a value that is no member.
    /// </summary>
    /// <remarks>Asked while a method is compiled, never for a value.</remarks>
    /// <param name="name">The member's first name (the one <see cref="NamesOf"/> put first); empty for a value that is no member.</param>
    protected virtual string Describe(string name) => name.Length == 0 ? "The value" : $"Property '{name}'";

    /// <summary>
    /// Whether a member of a target is read from this source. The default: true. As
    /// <see cref="Source{TItem}.Includes"/>, which says when it is asked.
    /// </summary>
    /// <param name="member">The property or field of the target type.</param>
    protected virtual bool Includes(MemberInfo member) => true;

    /// <summary>
    /// The names a member is looked for under, best first. The default: the names the engine has for it,
    /// the member's own name and those its <see cref="SourceNameAttribute"/> attributes give. As
    /// <see cref="Source{TItem}.NamesOf"/>, which says when it is asked.
    /// </summary>
    /// <param name="member">The property or field of the target type.</param>
    /// <param name="names">The names the engine has for it, best first.</param>
    protected virtual IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names) => names;

    /// <summary>
    /// What to throw when reading a value fails. The default is a <see cref="DataException"/> whose
    /// message is <paramref name="what"/>, a colon and the error's message, with the error as its
    /// inner exception. As <see cref="Source{TItem}.Failed"/>.
    /// </summary>
    /// <param name="error">What was thrown.</param>
    /// <param name="what">What was being done: "Property 'id' could not be read into Order.Id (Int32)".</param>
    protected virtual Exception Failed(Exception error, string what)
        => new DataException($"{what}: {error.Message}", error);

    Exception IUserFailures.Failed(Exception error, string what) => Failed(error, what);

    /// <summary>
    /// The compiled method that reads a target of the type the delegate type <typeparamref name="TRead"/> is
    /// closed over, for callers that read many values in a loop of their own. It is compiled on first use
    /// and kept in the instance.
    /// </summary>
    /// <typeparam name="TRead">The delegate type the constructor was given, closed over the target type.</typeparam>
    /// <exception cref="ArgumentException"><typeparamref name="TRead"/> is not that delegate type, closed.</exception>
    /// <exception cref="InvalidOperationException">The target cannot be read by this source: what is missing is named.</exception>
    public TRead For<TRead>() where TRead : Delegate
    {
        try
        {
            return (TRead)Root(TargetOf(typeof(TRead)));
        }
        catch (Exception error) when (error is CannotReadException or ReaderMisuseException)
        {
            throw new InvalidOperationException(error.Message, error);
        }
    }

    /// <summary>
    /// As <see cref="For{TRead}"/>, and false where this source cannot read the target, instead of throwing: it needs a
    /// read, a way to meet members, elements or entries that was not registered, or a shape this kind
    /// of source does not build (a dictionary whose keys are not text, an abstract class).
    /// </summary>
    /// <param name="read">The method, when there is one.</param>
    /// <typeparam name="TRead">The delegate type the constructor was given, closed over the target type.</typeparam>
    /// <returns>Whether the target can be read.</returns>
    /// <exception cref="ArgumentException"><typeparamref name="TRead"/> is not that delegate type, closed.</exception>
    /// <exception cref="InvalidOperationException">
    /// The source was written wrongly, and does not only lack something the target needs: its
    /// <see cref="Lookup"/> gives an object of the wrong class, or an open read gives a delegate of another type.
    /// </exception>
    public bool TryFor<TRead>(out TRead? read) where TRead : Delegate
    {
        Type target = TargetOf(typeof(TRead));

        try
        {
            read = (TRead)Root(target);
            return true;
        }
        catch (CannotReadException)
        {
            read = null;
            return false;
        }
        catch (ReaderMisuseException error)
        {
            throw new InvalidOperationException(error.Message, error);
        }
    }

    /// <summary>The type <paramref name="read"/> is closed over.</summary>
    private Type TargetOf(Type read)
        => read.IsGenericType && read.GetGenericTypeDefinition() == _read
            ? read.GetGenericArguments()[0]
            : throw new ArgumentException($"{Routes.Name(read)} is not a {Routes.Name(_read)}, the delegate type this source reads through, closed over a target type.");

    /// <summary>The method for a target as its caller sees it: one that reports what it refuses as the root of a reading.</summary>
    private Delegate Root(Type target)
    {
        if (_roots.TryGetValue(target, out Delegate? known))
        {
            return known;
        }

        lock (_gate)
        {
            if (_roots.TryGetValue(target, out known))
            {
                return known;
            }

            Delegate inner = Create(target, new CompileScope());
            Delegate root = ReaderLoops.NeedsRoot(this, target) ? ReaderLoops.Root(this, inner, target) : inner;
            _roots[target] = root;
            return root;
        }
    }

    /// <summary>The type of the reader.</summary>
    internal Type ReaderType => _reader;

    /// <summary>The delegate type of the method for a target.</summary>
    internal Type ReadType(Type target) => _read.MakeGenericType(target);

    /// <summary>Whether this class overrides <see cref="Includes"/> or <see cref="NamesOf"/>.</summary>
    internal bool NamesMembers => _includes || _namesOf;

    /// <summary>The names a member is looked for under, as <see cref="Includes"/> and <see cref="NamesOf"/> say: none when it is left out.</summary>
    internal string[] MemberNames(MemberInfo member, string[] names)
    {
        if (_includes && !Includes(member))
        {
            return [];
        }

        return _namesOf ? NamesOf(member, names) is { } given ? [.. given] : [] : names;
    }

    internal string DescribeValue(string name) => Describe(name);

    internal object NamesFor(IReadOnlyList<string> names, Type expected)
    {
        object? lookup = Lookup(names);

        return lookup != null && expected.IsInstanceOfType(lookup)
            ? lookup
            : throw new ReaderMisuseException(
                $"{GetType().Name}.Lookup gave {(lookup == null ? "null" : Routes.Name(lookup.GetType()))}, and the next of Members takes a {Routes.Name(expected)}.");
    }

    /// <summary>The test for a null value.</summary>
    internal Delegate NullCall => _isNull ?? throw Missing(nameof(Null), "any target is read");

    internal Delegate SkipCall => _skip ?? throw Missing(nameof(Skip), "a member with more than one name is read");

    internal Delegate MembersBegin => _membersBegin ?? throw Missing(nameof(Members), "an object is read");

    internal Delegate MembersNext => _membersNext!;

    internal Delegate ItemsBegin => _itemsBegin ?? throw Missing(nameof(Items), "a list is read");

    internal Delegate ItemsNext => _itemsNext!;

    internal Delegate EntriesBegin => _entriesBegin ?? throw Missing(nameof(Entries), "a dictionary is read");

    internal Delegate EntriesNext => _entriesNext!;

    private CannotReadException Missing(string registration, string when)
        => new($"{GetType().Name} has not registered {registration}, which is needed when {when}.");

    /// <summary>
    /// The read of a single value of exactly <paramref name="type"/>, registered or opened; null when
    /// there is none. Asked only while a method is compiled, which holds the lock.
    /// </summary>
    internal Delegate? Direct(Type type)
    {
        if (_values.TryGetValue(type, out Delegate? exact))
        {
            return exact;
        }

        if (_opened.TryGetValue(type, out Delegate? known))
        {
            return known;
        }

        Delegate? found = null;

        foreach (Func<Type, Delegate?> open in _opens)
        {
            if (open(type) is not { } given)
            {
                continue;
            }

            Type expected = ReadType(type);

            if (given.GetType() != expected)
            {
                throw new ReaderMisuseException(
                    $"{GetType().Name} reads {Routes.Name(type)} with a {Routes.Name(given.GetType())}, which is not the {Routes.Name(expected)} it must give.");
            }

            found = given;
            break;
        }

        _opened[type] = found;
        return found;
    }

    /// <summary>Whether a type is read as one value.</summary>
    internal bool HasRead(Type type) => Direct(type) != null;

    /// <summary>
    /// Whether a target is read as one value or collection, and not member by member: it has a read, or
    /// is not an object with members of its own.
    /// </summary>
    internal bool IsSingle(Type target)
    {
        Type core = Nullable.GetUnderlyingType(target) ?? target;
        return target != core || HasRead(core) || !SourceBinding.IsObject(core) || core == typeof(object);
    }

    /// <summary>The method for a target, compiled if it is not yet.</summary>
    /// <param name="target">What is read.</param>
    /// <param name="scope">The types whose methods are being compiled further out.</param>
    internal Delegate Create(Type target, CompileScope scope)
    {
        if (_creates.TryGetValue(target, out Delegate? made))
        {
            return made;
        }

        lock (_gate)
        {
            if (_creates.TryGetValue(target, out made))
            {
                return made;
            }

            if (scope.TryGet(target, out made))
            {
                return made!;
            }

            scope.Enter(target);
            bool compiled = false;

            try
            {
                Delegate map = Compile(target, scope);
                scope.Add(target, map);
                compiled = true;
                return map;
            }
            finally
            {
                scope.Leave(target);

                // Kept only when the outermost method is made: a method that refers to one that failed is not.
                if (scope.Done)
                {
                    IReadOnlyList<KeyValuePair<Type, Delegate>> methods = scope.TakeMade();

                    if (compiled)
                    {
                        foreach ((Type type, Delegate method) in methods)
                        {
                            _creates[type] = method;
                        }
                    }
                }
            }
        }
    }

    private Delegate Compile(Type target, CompileScope scope)
    {
        _ = NullCall;
        Type core = Nullable.GetUnderlyingType(target) ?? target;

        if (target == core && !HasRead(core) && ReaderLoops.IsCollection(target))
        {
            return ReaderLoops.Collection(this, target, scope);
        }

        if (!IsSingle(target))
        {
            if (core.IsAbstract || core.IsInterface)
            {
                throw new CannotReadException($"{Routes.Name(core)} cannot be read from {Description}: it is abstract, and has no read of its own.");
            }

            _ = MembersBegin;
        }

        try
        {
            return PlanEmitter.CreateReading(new ReaderMapSource(this, scope), _reader, ReadType(target), target);
        }
        catch (InvalidOperationException error) when (error is not CannotReadException and not ReaderMisuseException)
        {
            throw new CannotReadException(error.Message, error);
        }
    }

    /// <summary>
    /// How a value of a wanted type (not nullable) is read: by the registered read, else as a collection
    /// or an object by a method of its own, compiled now unless it is being compiled further out.
    /// </summary>
    internal ReaderRead ReadOf(Type wanted, CompileScope scope)
    {
        if (Direct(wanted) is { } read)
        {
            return new DirectRead(read, wanted);
        }

        if (!ReaderLoops.IsCollection(wanted) && (!SourceBinding.IsObject(wanted) || wanted == typeof(object)))
        {
            throw new CannotReadException($"{Routes.Name(wanted)} cannot be read from {Description}: it has no read registered with Value.");
        }

        if (ReaderLoops.IsCollection(wanted))
        {
            ReaderLoops.Check(this, wanted);
        }
        else if (wanted.IsAbstract || wanted.IsInterface)
        {
            throw new CannotReadException($"{Routes.Name(wanted)} cannot be read from {Description}: it is abstract, and has no read of its own.");
        }

        return scope.Contains(wanted)
            ? new HeldRead(new ReaderMethod(this, wanted), wanted, ReadType(wanted))
            : new MethodRead(Create(wanted, scope), wanted);
    }

    /// <summary>The method for a target, outside any compilation.</summary>
    internal Delegate MethodFor(Type target) => Create(target, new CompileScope());

    private void Register(ref Delegate? place, Delegate given, string name, Type returns, Type?[] others)
    {
        ArgumentNullException.ThrowIfNull(given);
        Check(given, name, returns, others);

        lock (_gate)
        {
            if (place != null)
            {
                throw new InvalidOperationException($"{name} is registered already.");
            }

            place = given;
        }
    }

    /// <summary>The shape of a read, as the messages say it.</summary>
    private string ReadShape() => $"{Routes.Name(_read)}: T (ref {Routes.Name(_reader)})";

    /// <summary>
    /// Checks the shape of a registered delegate: what it returns, and the reader by reference first and then
    /// <paramref name="others"/>, where null stands for any class.
    /// </summary>
    private void Check(Delegate given, string name, Type returns, Type?[] others)
    {
        MethodInfo invoke = given.GetType().GetMethod("Invoke")!;
        ParameterInfo[] parameters = invoke.GetParameters();
        bool right = invoke.ReturnType == returns
            && parameters.Length == others.Length + 1
            && IsPlainReference(parameters[0])
            && parameters[0].ParameterType == _reader.MakeByRefType();

        for (int i = 0; right && i < others.Length; i++)
        {
            Type taken = parameters[i + 1].ParameterType;
            right = others[i] == null ? !taken.IsValueType && !taken.IsByRef && !taken.IsPointer : taken == others[i];
        }

        if (!right)
        {
            string text = $"{Spell(returns)} (ref {Routes.Name(_reader)}{string.Concat(others.Select(other => ", " + (other == null ? "a class" : Spell(other))))})";

            throw new ArgumentException($"{name} takes a delegate of the shape {text}, and this is a {Routes.Name(given.GetType())}.", nameof(given));
        }
    }

    /// <summary>
    /// Whether a parameter is taken as <c>ref</c>: not <c>in</c>, <c>out</c> or <c>ref readonly</c>, which have the
    /// same type and say something else about what the method does with the reader.
    /// </summary>
    private static bool IsPlainReference(ParameterInfo parameter)
        => parameter.ParameterType.IsByRef
            && !parameter.IsIn
            && !parameter.IsOut
            && parameter.GetRequiredCustomModifiers().Length == 0
            && !parameter.GetCustomAttributes(false).Any(attribute => attribute.GetType().Name is "RequiresLocationAttribute" or "IsReadOnlyAttribute");

    private static string Spell(Type type)
        => type == typeof(void) ? "void" : type == typeof(bool) ? "bool" : type == typeof(int) ? "int" : type == typeof(string) ? "string?" : Routes.Name(type);

    private static bool Overridden(Type type, string name, params Type[] parameters)
    {
        for (Type? current = type; current != null && current != typeof(ReaderSource); current = current.BaseType)
        {
            MethodInfo? declared = current.GetMethod(
                name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, parameters, null);

            if (declared is { IsVirtual: true } && declared.GetBaseDefinition().DeclaringType == typeof(ReaderSource))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>A target that a reader source cannot build: what is missing, or the shape it does not build.</summary>
internal sealed class CannotReadException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>A reader source that was written wrongly: a lookup or an open read that gives the wrong thing.</summary>
internal sealed class ReaderMisuseException(string message) : InvalidOperationException(message);
