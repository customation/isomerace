using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace IsomerAce;

/// <summary>
/// A <see cref="Source{TItem}"/> written by a caller, as the engine reads it:
/// one instance for one compilation, as the contract says
/// (<see cref="MapSource"/>), since its values hold what they emit into.
/// </summary>
/// <remarks>
/// A source that knows its value names in order (<see cref="Source{TItem}.Names"/>)
/// is a list of columns: a scalar target is made from the first value, a tuple
/// by position, as for a result's columns. One that does not is a bag of
/// values found by name: only an object is filled from it, and a scalar is
/// made from the item itself.
/// </remarks>
/// <param name="source">The caller's source.</param>
/// <param name="scope">The target types whose methods are being compiled, from the outermost to this one.</param>
/// <param name="reports">
/// Whether the compiled method reports a failure through the source. False for the method of a
/// collection's element that is a single value: the collection names the element by its place, and the
/// member's read reports that.
/// </param>
internal sealed class UserSource<TItem>(Source<TItem> source, CompileScope scope, bool reports = true) : MapSource
{
    private readonly IReadOnlyList<string>? _names = source.ValueNames;
    private IReadOnlyList<SourceValue>? _ordered;
    private readonly Dictionary<(Type From, Type To), Delegate?> _opened = [];
    private readonly Dictionary<(MemberInfo Member, string Names), string[]> _named = [];

    public Source<TItem> Source => source;

    public CompileScope Scope => scope;

    public override string Description => source.Description;

    /// <summary>
    /// The conversion the source's open conversions give from <paramref name="from"/>
    /// to <paramref name="to"/>, or null when none does. Asked once in this
    /// method's compilation for each pair; a nested type's method has its own.
    /// </summary>
    /// <exception cref="InvalidOperationException">An open conversion gave a delegate that is not a <c>Func&lt;from, to&gt;</c>.</exception>
    public Delegate? Open(Type from, Type to)
    {
        if (_opened.TryGetValue((from, to), out Delegate? known))
        {
            return known;
        }

        Delegate? found = null;

        foreach ((Type opened, Func<Type, Delegate?> ask) in source.OpenConverts)
        {
            if (opened != from || ask(to) is not { } given)
            {
                continue;
            }

            Type expected = typeof(Func<,>).MakeGenericType(from, to);

            if (given.GetType() != expected)
            {
                throw new InvalidOperationException(
                    $"{source.GetType().Name} converts {Routes.Name(from)} to {Routes.Name(to)} with a {Routes.Name(given.GetType())}, which is not the {Routes.Name(expected)} it must give.");
            }

            found = given;
            break;
        }

        _opened[(from, to)] = found;
        return found;
    }

    public override SourceValue? Find(IEnumerable<string> names)
        => source.FindValue(names as IReadOnlyList<string> ?? [.. names]) is { } value ? new UserValue<TItem>(this, value) : null;

    public override IReadOnlyList<SourceValue>? Ordered => _names == null ? null : _ordered ??= Values(_names);

    /// <summary>The names the source lists, each with the value it finds for it; null for a source without names.</summary>
    public override IReadOnlyList<(string Name, SourceValue Value)>? Named
        => _names == null ? null : [.. _names.Select((name, index) => (name, Ordered![index]))];

    public override bool IsSingle(Type target)
        // Of a source that does not say its names every part would be there, so its own read of the type comes first.
        => (_names == null && TextTypes.HasParts(target) && Makes(target)) || IsOneValue(target, () => Makes(target)) || (_names == null && (!SourceBinding.IsObject(target) || HandedOn(target) || ConvertsTo(target)));

    /// <summary>Whether the first of the values, or without names the item itself, can be read as <paramref name="target"/>.</summary>
    private bool Makes(Type target)
        => _names is { Count: 0 }
            || (_names == null ? [typeof(TItem)] : ((UserValue<TItem>)Ordered![0]).Types).Any(from
                => ValueConversion.IsKnown(from, target)
                    || Open(from, target) != null
                    || source.Converts.Any(convert => convert.From == from && ValueConversion.IsKnown(convert.To, target)));

    /// <summary>
    /// Whether the item itself is what <paramref name="target"/> asks for: an interface or an abstract
    /// class the item is, which cannot be built from values, or the item's own type where that is a
    /// struct. It is then a single value, read as the value as it is: handed on, or converted by the
    /// source's exact conversion to it.
    /// </summary>
    private static bool HandedOn(Type target)
        => target.IsAssignableFrom(typeof(TItem)) && (target.IsInterface || target.IsAbstract || typeof(TItem).IsValueType);

    /// <summary>
    /// Whether the source converts an item to <paramref name="target"/> (or, for a nullable, to the type it holds):
    /// by a conversion registered for exactly that type, or by an open conversion that answers for it. The target
    /// is then one value, made by the conversion, whatever members it has. Asked while a method is compiled, never
    /// for an item.
    /// </summary>
    private bool ConvertsTo(Type target)
    {
        Type core = Nullable.GetUnderlyingType(target) ?? target;

        foreach ((Type from, Type to, _) in source.Converts)
        {
            if (from == typeof(TItem) && (to == target || to == core))
            {
                return true;
            }
        }

        return Open(typeof(TItem), target) != null || (core != target && Open(typeof(TItem), core) != null);
    }

    /// <summary>A single value is the first of the values; or, without names, the item itself.</summary>
    public override SourceValue Single(Type target)
    {
        if (_names == null)
        {
            return new UserValue<TItem>(this, SourceValue<TItem>.OfItem(Description));
        }

        return _names.Count == 0
            ? throw new InvalidOperationException($"A {target.Name} cannot be read: {Description} has no values.")
            : Ordered![0];
    }

    public override bool NamesMembers => source.NamesMembers;

    public override string[] NamesOf(MemberInfo member, string[] names)
    {
        // The same member is met again for each place it is looked at: the source is asked once for each answer.
        (MemberInfo, string) key = (member, string.Join("\n", names));

        if (!_named.TryGetValue(key, out string[]? known))
        {
            known = source.MemberNames(member, names);
            _named[key] = known;
        }

        return known;
    }

    public override bool HasPrefixedValues => source.PrefixedValues;

    public override bool Folds => source.Folds;

    public override bool ReadsInOrder => source.ReadsInOrder;

    public override bool CanBeNull => !typeof(TItem).IsValueType;

    private static readonly MethodInfo ItemIsNullMethod = typeof(Source<TItem>).GetMethod(nameof(Source<TItem>.ItemIsNull), BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly MethodInfo ItemRefusalMethod = typeof(Source<TItem>).GetMethod(nameof(Source<TItem>.ItemRefusal), BindingFlags.Instance | BindingFlags.NonPublic)!;

    public override bool TestsNull => source.TestsNull;

    public override void EmitIsNull(EmitContext context) => EmitIsNull(context, () => context.IL.Emit(OpCodes.Ldarg_1));

    /// <summary>Pushes whether the item that <paramref name="loadItem"/> pushes is null by the source's own test.</summary>
    public void EmitIsNull(EmitContext context, Action loadItem)
    {
        context.EmitConstant(source, typeof(Source<TItem>));
        loadItem();
        context.IL.Emit(OpCodes.Callvirt, ItemIsNullMethod);
    }

    public override bool RefusesItems => source.RefusesItems;

    public override void EmitRefusal(EmitContext context)
    {
        context.EmitConstant(source, typeof(Source<TItem>));
        context.IL.Emit(OpCodes.Ldarg_1);
        context.IL.Emit(OpCodes.Callvirt, ItemRefusalMethod);
    }

    public override Func<TFrom, TTarget> Rooted<TFrom, TTarget>(Func<TFrom, TTarget> map)
        => RefusesItems && map is Func<TItem, TTarget> own ? (Func<TFrom, TTarget>)(object)UserReports.Guard(source, own) : map;

    private static readonly MethodInfo Reporter = typeof(UserReports).GetMethod(nameof(UserReports.Report))!;

    public override MethodInfo? FailureReporter => reports ? Reporter : null;

    public override object? ReporterState => source;

    private IReadOnlyList<SourceValue> Values(IReadOnlyList<string> names)
    {
        SourceValue[] values = new SourceValue[names.Count];

        for (int i = 0; i < values.Length; i++)
        {
            values[i] = Find([names[i]])
                ?? throw new InvalidOperationException($"{Description} has no value for '{names[i]}', which it lists among its names.");
        }

        return values;
    }
}

/// <summary>
/// The target types whose methods are being compiled for one source, outermost
/// first. A type that contains itself meets its own type here, and its method
/// is then looked up when it is first used, as it cannot be had yet. The
/// methods made on the way are held here until the outermost one is made: a
/// method that refers to one that failed is not kept.
/// </summary>
internal sealed class CompileScope
{
    private readonly HashSet<Type> _types = [];
    private readonly Dictionary<Type, Delegate> _made = [];

    public bool Contains(Type target) => _types.Contains(target);

    public void Enter(Type target) => _types.Add(target);

    public void Leave(Type target) => _types.Remove(target);

    /// <summary>Whether no method is being compiled any more: the outermost one is done.</summary>
    public bool Done => _types.Count == 0;

    /// <summary>The method made in this scope for the type, if any.</summary>
    public bool TryGet(Type target, out Delegate? made) => _made.TryGetValue(target, out made);

    public void Add(Type target, Delegate made) => _made[target] = made;

    /// <summary>The methods made in this scope, which are then no longer held here.</summary>
    public IReadOnlyList<KeyValuePair<Type, Delegate>> TakeMade()
    {
        KeyValuePair<Type, Delegate>[] made = [.. _made];
        _made.Clear();
        return made;
    }
}

/// <summary>What a user source says when a read fails, for the failure reporter to call.</summary>
internal interface IUserFailures
{
    Exception Failed(Exception error, string what);
}

/// <summary>
/// An item that a source refuses to read value by value (<c>NotAnObject</c>),
/// thrown at the start of the method that would build an object from it. The
/// method that called it names the member it was the value of; at the root of a
/// mapping the source's own entry points name the type.
/// </summary>
internal sealed class ItemRefusedException(string message) : InvalidOperationException(message);

/// <summary>The failure reporter of user sources.</summary>
internal static class UserReports
{
    private static readonly object Marker = new();

    /// <summary>What the source has already reported: a failure passes the methods that call each other as it is.</summary>
    private static readonly ConditionalWeakTable<Exception, object> Reported = new();

    /// <summary>
    /// Called from a compiled method's catch block: hands the failure to the
    /// source, with what was being read and for which member. A failure the
    /// source has reported already, in a method this one called, passes as it is.
    /// </summary>
    /// <param name="exception">What was thrown.</param>
    /// <param name="step">What the compiled method was doing.</param>
    /// <param name="constants">The compiled method's constants: the descriptions, then the source.</param>
    public static Exception Report(Exception exception, int step, object?[] constants)
    {
        if (Reported.TryGetValue(exception, out _))
        {
            ExceptionDispatchInfo.Capture(exception).Throw();
        }

        Exception reported = ((IUserFailures)constants[1]!).Failed(exception, PlanEmitter.Describe(step, constants));
        Reported.GetValue(reported, static _ => Marker);
        return reported;
    }

    /// <summary>
    /// What to throw for a failure that nothing has reported yet: the source's failure for
    /// <paramref name="what"/>. It counts as reported, as what a method reports does.
    /// </summary>
    /// <param name="source">The source whose reading failed.</param>
    /// <param name="error">What was thrown.</param>
    /// <param name="what">What was being done.</param>
    public static Exception Failed(IUserFailures source, Exception error, string what)
    {
        Exception reported = source.Failed(error, what);
        Reported.GetValue(reported, static _ => Marker);
        return reported;
    }

    /// <summary>Whether the source has reported this failure already.</summary>
    public static bool IsReported(Exception exception) => Reported.TryGetValue(exception, out _);

    /// <summary>
    /// <paramref name="inner"/> as the root of a mapping calls it: an item it refuses is reported as the
    /// type that could not be read, which no method around it can name a member for.
    /// </summary>
    /// <param name="source">The source whose method it is.</param>
    /// <param name="inner">The compiled method.</param>
    public static Func<TItem, TTarget> Guard<TItem, TTarget>(IUserFailures source, Func<TItem, TTarget> inner)
        => item =>
        {
            try
            {
                return inner(item);
            }
            catch (ItemRefusedException refusal)
            {
                throw Refused(source, refusal, typeof(TTarget));
            }
        };

    /// <summary>
    /// What to throw for an item refused at the root of a mapping: the source's
    /// failure for "Order could not be read" and the refusal's text. It counts as
    /// reported, as what a method reports does.
    /// </summary>
    /// <param name="source">The source that refused the item.</param>
    /// <param name="refusal">The refusal.</param>
    /// <param name="target">The type that was to be made.</param>
    public static Exception Refused(IUserFailures source, ItemRefusedException refusal, Type target)
    {
        Exception reported = source.Failed(refusal, $"{Routes.Name(target)} could not be read");
        Reported.GetValue(reported, static _ => Marker);
        return reported;
    }
}
