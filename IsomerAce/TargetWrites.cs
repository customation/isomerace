using System.Collections.Concurrent;

namespace IsomerAce;

/// <summary>A put a target registered: the exact type it takes, and the delegate.</summary>
/// <param name="Type">What the put takes: <c>Put&lt;T&gt;</c> or <c>PutElement&lt;T&gt;</c>'s T.</param>
/// <param name="Function">The <c>Action</c> the target gave.</param>
internal sealed record PutFunction(Type Type, Delegate Function);

/// <summary>What begins and ends something a target writes.</summary>
/// <param name="Begin">Called before the values.</param>
/// <param name="End">Called after them.</param>
internal sealed record Around(Delegate Begin, Delegate End);

/// <summary>
/// What a <see cref="Target{TWriter, TName}"/> can write, as it registered it,
/// and the choice of a put for a value by the rules the target is documented
/// to follow. Filled in the target's constructor; fixed when the first method
/// is compiled, since a compiled method would not see a later change.
/// </summary>
internal sealed class TargetWrites<TWriter, TName>
{
    /// <summary>The numbers that hold every value of a number, widest last.</summary>
    private static readonly Dictionary<Type, Type[]> Wider = new()
    {
        [typeof(sbyte)] = [typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(byte)] = [typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)],
        [typeof(short)] = [typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal)],
        [typeof(ushort)] = [typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)],
        [typeof(int)] = [typeof(long), typeof(double), typeof(decimal)],
        [typeof(uint)] = [typeof(long), typeof(ulong), typeof(double), typeof(decimal)],
        [typeof(long)] = [typeof(decimal)],
        [typeof(ulong)] = [typeof(decimal)],
        [typeof(float)] = [typeof(double)],
    };

    private readonly Lock _gate = new();
    private readonly Lock _openGate = new();
    private readonly Type _target;
    private volatile bool _fixed;
    private volatile PutFunction[] _puts = [];
    private volatile PutFunction[] _elementPuts = [];
    private volatile Func<Type, Delegate?>[] _openPuts = [];
    private volatile Func<Type, Delegate?>[] _openElementPuts = [];
    private readonly ConcurrentDictionary<Type, PutFunction?> _openNamed = new();
    private readonly ConcurrentDictionary<Type, PutFunction?> _openElements = new();

    /// <param name="target">The class of the target these registrations are of, which messages name.</param>
    public TargetWrites(Type target) => _target = target;

    /// <summary>How a named value that is missing or null is written; null to leave it out.</summary>
    public Action<TWriter, TName>? PutNull { get; private set; }

    /// <summary>Whether a member, a flattened member or a column that holds null is written by <see cref="PutNull"/>; a dictionary entry is, whatever this says.</summary>
    public bool NullMembers { get; private set; } = true;

    /// <summary>How a null element is written; null to leave it out.</summary>
    public Action<TWriter>? PutNullElement { get; private set; }

    /// <summary>What begins and ends an object without a name; null for nothing.</summary>
    public Around? Item { get; private set; }

    /// <summary>What begins and ends an object under a name; null when there is none.</summary>
    public Around? Nested { get; private set; }

    /// <summary>What begins and ends a collection under a name; null when there is none.</summary>
    public Around? Collection { get; private set; }

    /// <summary>What begins and ends a collection without a name; null for nothing.</summary>
    public Around? Items { get; private set; }

    /// <summary>Fixes the registrations: no more are accepted.</summary>
    public void Fix()
    {
        if (!_fixed)
        {
            lock (_gate)
            {
                _fixed = true;
            }
        }
    }

    public void AddPut(Type type, Delegate put) => Register(() => _puts = Replace(_puts, type, put));

    public void AddElementPut(Type type, Delegate put) => Register(() => _elementPuts = Replace(_elementPuts, type, put));

    public void AddOpenPut(Func<Type, Delegate?> put) => Register(() => _openPuts = Added(_openPuts, put));

    public void AddOpenElementPut(Func<Type, Delegate?> put) => Register(() => _openElementPuts = Added(_openElementPuts, put));

    /// <summary>In the order of registration, but one that is asked last (<see cref="AskedLastAttribute"/>) after all the others.</summary>
    private static Func<Type, Delegate?>[] Added(Func<Type, Delegate?>[] puts, Func<Type, Delegate?> put)
        => [.. puts.Append(put).OrderBy(static ask => ask.Method.IsDefined(typeof(AskedLastAttribute), false))];

    public void SetPutNull(Action<TWriter, TName> put, bool members)
        => Register(() =>
        {
            PutNull = put;
            NullMembers = members;
        });

    public void SetPutNullElement(Action<TWriter> put) => Register(() => PutNullElement = put);

    public void SetItem(Action<TWriter> begin, Action<TWriter> end) => Register(() => Item = new Around(begin, end));

    public void SetNested(Action<TWriter, TName> begin, Action<TWriter> end) => Register(() => Nested = new Around(begin, end));

    public void SetCollection(Action<TWriter, TName> begin, Action<TWriter> end) => Register(() => Collection = new Around(begin, end));

    public void SetItems(Action<TWriter> begin, Action<TWriter> end) => Register(() => Items = new Around(begin, end));

    private void Register(Action register)
    {
        lock (_gate)
        {
            if (_fixed)
            {
                throw new InvalidOperationException(
                    "What a target can write cannot be changed after it has compiled a method: register in the constructor.");
            }

            register();
        }
    }

    /// <summary>A later registration of a type replaces the earlier one and keeps its place in the order.</summary>
    private static PutFunction[] Replace(PutFunction[] puts, Type type, Delegate put)
    {
        PutFunction[] result = [.. puts];
        int index = Array.FindIndex(result, existing => existing.Type == type);

        if (index >= 0)
        {
            result[index] = new PutFunction(type, put);
            return result;
        }

        return [.. result, new PutFunction(type, put)];
    }

    private PutFunction[] Puts(bool named) => named ? _puts : _elementPuts;

    /// <summary>The put for exactly <paramref name="type"/>, or null.</summary>
    public PutFunction? Exact(Type type, bool named) => Array.Find(Puts(named), put => put.Type == type);

    /// <summary>
    /// The put an open <c>Put</c> or <c>PutElement</c> gives for exactly
    /// <paramref name="type"/>, or null when none does: each is asked in the
    /// order of registration, once for each type, and the answer is kept.
    /// </summary>
    /// <exception cref="InvalidOperationException">A registration gave a delegate that is not exactly the action the put takes.</exception>
    public PutFunction? Open(Type type, bool named)
    {
        Func<Type, Delegate?>[] asked = named ? _openPuts : _openElementPuts;

        if (asked.Length == 0)
        {
            return null;
        }

        ConcurrentDictionary<Type, PutFunction?> kept = named ? _openNamed : _openElements;

        if (kept.TryGetValue(type, out PutFunction? found))
        {
            return found;
        }

        lock (_openGate)
        {
            if (kept.TryGetValue(type, out found))
            {
                return found;
            }

            found = Ask(asked, type, named);
            kept[type] = found;
            return found;
        }
    }

    private PutFunction? Ask(Func<Type, Delegate?>[] asked, Type type, bool named)
    {
        Type wanted = named
            ? typeof(Action<,,>).MakeGenericType(typeof(TWriter), typeof(TName), type)
            : typeof(Action<,>).MakeGenericType(typeof(TWriter), type);

        foreach (Func<Type, Delegate?> ask in asked)
        {
            if (ask(type) is not { } given)
            {
                continue;
            }

            return given.GetType() == wanted
                ? new PutFunction(type, given)
                : throw new InvalidOperationException(
                    $"{_target.Name} gave {Article(Text(given.GetType()))} as the {(named ? "Put" : "PutElement")} for {Text(type)}: "
                    + $"{Article(Text(wanted))} is wanted.");
        }

        return null;
    }

    /// <summary>A name with the article that goes before it: "an Action", "a Func".</summary>
    private static string Article(string name) => ("AEIOU".Contains(name[0]) ? "an " : "a ") + name;

    /// <summary>A type as written in code: <c>Action&lt;Writer, Name, Int32&gt;</c>.</summary>
    private static string Text(Type type)
        => type.IsGenericType
            ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(Text))}>"
            : type.Name;

    /// <summary>
    /// The first put whose type a conversion registered with
    /// <see cref="Mapper.AddConversion{TFrom, TTo}"/> makes of <paramref name="type"/>, or null.
    /// </summary>
    public PutFunction? Converted(Type type, bool named) => Array.Find(Puts(named), put => Conversions.HasCustom(type, put.Type));

    /// <summary>
    /// The first put, in the order they were registered, that takes a
    /// <paramref name="type"/> without loss, or null.
    /// </summary>
    public PutFunction? Lossless(Type type, bool named) => Array.Find(Puts(named), put => Takes(type, put.Type));

    /// <summary>
    /// The first put, in the order they were registered, for a value of <paramref name="type"/> that is one value although
    /// it has members: one that takes it without loss, or a <see cref="string"/>'s, which is given its text; else
    /// the put for <see cref="object"/>. Null when there is none.
    /// </summary>
    public PutFunction? Whole(Type type, bool named)
        => Array.Find(Puts(named), put => put.Type == typeof(string) || Takes(type, put.Type)) ?? Boxed(named);

    /// <summary>The put for <see cref="object"/>, which takes any value boxed; or null.</summary>
    public PutFunction? Boxed(bool named) => Exact(typeof(object), named);

    /// <summary>
    /// Whether a put for <paramref name="put"/> takes a value of
    /// <paramref name="value"/> without loss: it is one already, an enum is
    /// its own number, a number goes to one that holds every value of it, or
    /// the engine writes the value as text.
    /// </summary>
    private static bool Takes(Type value, Type put)
    {
        if (put == typeof(object))
        {
            return false;
        }

        if (ValueConversion.IsAssignable(value, put))
        {
            return true;
        }

        Type number = value.IsEnum ? Enum.GetUnderlyingType(value) : value;

        if (value.IsEnum && put == number)
        {
            return true;
        }

        if (Wider.TryGetValue(number, out Type[]? holders) && Array.IndexOf(holders, put) >= 0)
        {
            return true;
        }

        return put == typeof(string) && Conversions.Find(value, typeof(string)) != null;
    }
}
