using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace Customation.IsomerAce;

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
internal sealed class UserSource<TItem>(Source<TItem> source, CompileScope scope) : MapSource
{
    private readonly IReadOnlyList<string>? _names = source.Names;
    private IReadOnlyList<SourceValue>? _ordered;

    public Source<TItem> Source => source;

    public CompileScope Scope => scope;

    public override string Description => source.Description;

    public override SourceValue? Find(IEnumerable<string> names)
        => source.Find(names as IReadOnlyList<string> ?? [.. names]) is { } value ? new UserValue<TItem>(this, value) : null;

    public override IReadOnlyList<SourceValue>? Ordered => _names == null ? null : _ordered ??= Values(_names);

    /// <summary>The names the source lists, each with the value it finds for it; null for a source without names.</summary>
    public override IReadOnlyList<(string Name, SourceValue Value)>? Named
        => _names == null ? null : [.. _names.Select((name, index) => (name, Ordered![index]))];

    public override bool IsSingle(Type target)
        => _names == null ? !SourceBinding.IsObject(target) : TargetBinding.IsScalar(target);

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

    public override bool HasPrefixedValues => source.PrefixedValues;

    public override bool Folds => source.Folds;

    public override bool ReadsInOrder => source.ReadsInOrder;

    public override bool CanBeNull => !typeof(TItem).IsValueType;

    public override MethodInfo FailureReporter { get; } = typeof(UserReports).GetMethod(nameof(UserReports.Report))!;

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
}
