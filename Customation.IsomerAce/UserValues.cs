using System.Reflection;
using System.Reflection.Emit;

namespace Customation.IsomerAce;

/// <summary>
/// A value of a <see cref="Source{TItem}"/>, as the engine reads it: the
/// caller's description, and what the engine added to turn it into what a
/// member wants (<see cref="As"/>). Holds the locals its probe made, so one
/// instance serves one read.
/// </summary>
/// <remarks>
/// The probe runs the checks, then the read when that can tell the value is
/// missing; the load gives the value, then each step. A read that gives a
/// reference puts it in a local in the probe, so that null is a missing value.
/// </remarks>
internal sealed class UserValue<TItem> : SourceValue
{
    private readonly UserSource<TItem> _source;
    private readonly SourceValue<TItem> _value;
    private readonly ValueRead? _alternative;
    private readonly ValueStep[] _steps;

    /// <summary>What the probe read, for the load to push.</summary>
    private LocalBuilder? _local;

    /// <summary>What the probe made of it, steps and all, where a step can give a null reference.</summary>
    private LocalBuilder? _stepped;

    public UserValue(UserSource<TItem> source, SourceValue<TItem> value, ValueRead? alternative = null, ValueStep[]? steps = null)
    {
        _source = source;
        _value = value;
        _alternative = alternative;
        _steps = steps ?? [];
    }

    public override Type Type => _steps.Length > 0 ? _steps[^1].Type : _alternative?.Type ?? _value.Type;

    public override string Description => _value.Description;

    public override int Order => _value.Order;

    /// <summary>
    /// A reference is checked by the probe; a nullable value is left to the
    /// conversion. What a step gives can be null, as the caller's functions are,
    /// and so can the item itself, where it is the value.
    /// </summary>
    public override bool CanBeNull
        => ((_steps.Length > 0 || (_value.Kind == SourceValue<TItem>.ReadKind.Item && _alternative == null)) && !Type.IsValueType)
            || Nullable.GetUnderlyingType(Type) != null;

    public override bool HasProbe => _value.Missing.Length > 0 || IsTry || LoadsReference || StepsGiveReference;

    /// <summary>Whether what the steps give is a reference, which the probe checks: a null is a missing value.</summary>
    private bool StepsGiveReference => _steps.Length > 0 && !Type.IsValueType;

    /// <summary>The read that gives the value in the load: the alternative, or the caller's own, unless that is a try.</summary>
    private ValueRead? Loader => _alternative ?? (_value.Kind == SourceValue<TItem>.ReadKind.Of ? _value.Read : null);

    private bool IsTry => _value.Kind == SourceValue<TItem>.ReadKind.Try;

    private bool LoadsReference => Loader is { } loader && !loader.Type.IsValueType;

    // Two finds of one value give two of these; they are the same value.
    public override bool Equals(object? obj)
        => obj is UserValue<TItem> other
            && _value.Equals(other._value)
            && (_alternative == null ? other._alternative == null : other._alternative != null && _alternative.SameAs(other._alternative))
            && _steps.Length == other._steps.Length
            && _steps.Zip(other._steps, (step, otherStep) => step.SameAs(otherStep)).All(same => same);

    public override int GetHashCode() => _value.GetHashCode();

    public override void EmitProbe(EmitContext context, Label skip)
    {
        ILGenerator il = context.IL;

        // What an earlier probe left belongs to the place that probe was emitted in.
        _local = null;
        _stepped = null;

        foreach (ValueRead missing in _value.Missing)
        {
            missing.Emit(context);
            il.Emit(OpCodes.Brtrue, skip);
        }

        if (IsTry)
        {
            LocalBuilder tried = il.DeclareLocal(_value.Type);
            _value.Read!.Emit(context, () => il.Emit(OpCodes.Ldloca, tried));
            il.Emit(OpCodes.Brfalse, skip);

            // A null reference is no value, whatever reads the value in the load.
            if (!tried.LocalType.IsValueType)
            {
                il.Emit(OpCodes.Ldloc, tried);
                il.Emit(OpCodes.Brfalse, skip);
            }

            // An alternative gives the value; the call only said that there is one.
            if (_alternative == null)
            {
                _local = tried;
            }
        }

        if (_local == null && Loader is { } loader && !loader.Type.IsValueType)
        {
            _local = il.DeclareLocal(loader.Type);
            loader.Emit(context);
            il.Emit(OpCodes.Stloc, _local);
            il.Emit(OpCodes.Ldloc, _local);
            il.Emit(OpCodes.Brfalse, skip);
        }

        if (StepsGiveReference)
        {
            // What a step gives can be null, as the caller's functions are: that is a missing value too.
            _stepped = il.DeclareLocal(Type);
            EmitBase(context);
            EmitSteps(context);
            il.Emit(OpCodes.Stloc, _stepped);
            il.Emit(OpCodes.Ldloc, _stepped);
            il.Emit(OpCodes.Brfalse, skip);
        }
    }

    public override void EmitLoad(EmitContext context)
    {
        if (_stepped != null)
        {
            context.IL.Emit(OpCodes.Ldloc, _stepped);
            return;
        }

        EmitBase(context);
        EmitSteps(context);
    }

    /// <summary>Pushes the value as the source has it, before the steps.</summary>
    private void EmitBase(EmitContext context)
    {
        if (_local != null)
        {
            context.IL.Emit(OpCodes.Ldloc, _local);
        }
        else if (Loader is { } loader)
        {
            loader.Emit(context);
        }
        else
        {
            context.IL.Emit(OpCodes.Ldarg_1);
        }
    }

    private void EmitSteps(EmitContext context)
    {
        foreach (ValueStep step in _steps)
        {
            step.Emit(context);
        }
    }

    /// <summary>
    /// What the member wants, by the order the source's rules give: an
    /// alternative read as exactly that; the value as it is; a conversion of
    /// the source to exactly that; an object the source fills value by value;
    /// a collection of what the source maps itself; a conversion to something
    /// the engine converts on from; else the value, for the engine to convert
    /// or fail with its own message.
    /// </summary>
    public override SourceValue As(Type wanted)
    {
        if (_alternative != null || _steps.Length > 0)
        {
            return this;
        }

        Type own = _value.Type;

        foreach (ValueRead alternative in _value.Alternatives)
        {
            if (alternative.Type == wanted)
            {
                return new UserValue<TItem>(_source, _value, alternative);
            }
        }

        if (ValueConversion.IsAssignable(own, wanted))
        {
            return this;
        }

        IReadOnlyList<(Type From, Type To, Delegate Function)> converts = _source.Source.Converts;

        foreach ((Type from, Type to, Delegate function) in converts)
        {
            if (from == own && to == wanted)
            {
                return With(new ConvertStep(function, own, to));
            }
        }

        if (own == typeof(TItem) && !_source.IsSingle(wanted) && CollectionMaps.Describe(typeof(IEnumerable<TItem>), wanted) == null)
        {
            return With(TargetOps<TItem>.For(wanted).Nested(_source));
        }

        if (Collection(own, wanted, converts) is { } collection)
        {
            return With(collection);
        }

        foreach ((Type from, Type to, Delegate function) in converts)
        {
            if (from == own
                && ValueConversion.Find(Nullable.GetUnderlyingType(to) ?? to, wanted).Kind
                    is ConversionKind.Assignable or ConversionKind.SameBits or ConversionKind.Method)
            {
                return With(new ConvertStep(function, own, to));
            }
        }

        return this;
    }

    /// <summary>
    /// The steps that turn a sequence of items into an array, list or set of
    /// <paramref name="wanted"/>'s element type, each item mapped by the
    /// source itself; null when <paramref name="wanted"/> is none of those or
    /// the value is no sequence of items and none of the conversions makes one.
    /// </summary>
    private ValueStep[]? Collection(Type own, Type wanted, IReadOnlyList<(Type From, Type To, Delegate Function)> converts)
    {
        if (CollectionMaps.Describe(typeof(IEnumerable<TItem>), wanted) is not { } pair)
        {
            return null;
        }

        if (typeof(IEnumerable<TItem>).IsAssignableFrom(own))
        {
            return [Elements(pair, own)];
        }

        foreach ((Type from, Type to, Delegate function) in converts)
        {
            if (from == own && to == typeof(IEnumerable<TItem>))
            {
                return [new ConvertStep(function, own, to), Elements(pair, to)];
            }
        }

        return null;
    }

    /// <summary>The step that builds the collection from the sequence of type <paramref name="sequence"/> on the stack.</summary>
    private ValueStep Elements((string Method, Type FromElement, Type ToElement) pair, Type sequence)
        => TargetOps<TItem>.For(pair.ToElement).Elements(_source, "Map" + pair.Method, sequence);

    private UserValue<TItem> With(params ValueStep[] steps) => new(_source, _value, null, steps);
}

/// <summary>What the engine adds after a value is loaded, to turn it into what a member wants.</summary>
internal abstract class ValueStep
{
    /// <summary>The type the step leaves on the stack.</summary>
    public abstract Type Type { get; }

    /// <summary>Replaces the value on the stack with the step's result.</summary>
    public abstract void Emit(EmitContext context);

    /// <summary>Whether both are the same step, as two finds of one value make it.</summary>
    public abstract bool SameAs(ValueStep other);
}

/// <summary>A conversion the source registered, called on the value.</summary>
internal sealed class ConvertStep(Delegate function, Type from, Type to) : ValueStep
{
    public override Type Type => to;

    public override void Emit(EmitContext context)
    {
        ILGenerator il = context.IL;
        LocalBuilder value = il.DeclareLocal(from);
        il.Emit(OpCodes.Stloc, value);
        DelegateCall.Emit(context, function, () => il.Emit(OpCodes.Ldloc, value));
    }

    public override bool SameAs(ValueStep other) => other is ConvertStep convert && function.Equals(convert.Called);

    private Delegate Called => function;
}

/// <summary>An item that is a nested object, mapped by the source's own method for the member's type.</summary>
internal sealed class NestedStep<TItem, TTarget>(SourceMethod<TItem, TTarget> method) : ValueStep
{
    private static readonly MethodInfo Map = typeof(SourceMethod<TItem, TTarget>).GetMethod("Map")!;

    public override Type Type => typeof(TTarget);

    public override void Emit(EmitContext context)
    {
        ILGenerator il = context.IL;
        LocalBuilder item = il.DeclareLocal(typeof(TItem));
        il.Emit(OpCodes.Stloc, item);
        context.EmitConstant(method, typeof(SourceMethod<TItem, TTarget>));
        il.Emit(OpCodes.Ldloc, item);
        il.Emit(OpCodes.Callvirt, Map);
    }

    public override bool SameAs(ValueStep other) => other is NestedStep<TItem, TTarget>;
}

/// <summary>A sequence of items, built into an array, list or set of what the source maps each item to.</summary>
/// <param name="builder">The <see cref="CollectionMaps"/> method that builds it, closed over the item and element types.</param>
/// <param name="map">Maps one item.</param>
/// <param name="from">The type of the sequence on the stack.</param>
internal sealed class CollectionStep<TItem, TElement>(MethodInfo builder, Func<TItem, TElement> map, Type from) : ValueStep
{
    public override Type Type => builder.ReturnType;

    public override void Emit(EmitContext context)
    {
        if (from.IsValueType)
        {
            context.IL.Emit(OpCodes.Box, from);
        }

        context.EmitConstant(map, typeof(Func<TItem, TElement>));
        context.IL.Emit(OpCodes.Call, builder);
    }

    public override bool SameAs(ValueStep other) => other is CollectionStep<TItem, TElement> step && step.Builder == builder;

    private MethodInfo Builder => builder;
}

/// <summary>
/// The source's method for one target type, held by the code that calls it.
/// Where the method was there when the holder was made it is held; where the
/// type contains itself, so that the method was being compiled, it is looked
/// up on first use.
/// </summary>
internal sealed class SourceMethod<TItem, TTarget>(Source<TItem> source, Func<TItem, TTarget>? map)
{
    private Func<TItem, TTarget>? _map = map;

    /// <summary>The method as a delegate, for code that maps many items.</summary>
    public Func<TItem, TTarget> Function => _map ?? Map;

    public TTarget Map(TItem item) => (_map ??= source.For<TTarget>())(item);
}

/// <summary>Makes the steps that map items to one target type. One class per type, made when a source is compiled.</summary>
internal abstract class TargetOps<TItem>
{
    public static TargetOps<TItem> For(Type target)
        => (TargetOps<TItem>)Activator.CreateInstance(typeof(TargetOps<,>).MakeGenericType(typeof(TItem), target))!;

    /// <summary>The step that maps an item to the target by the source's method, compiled now.</summary>
    public abstract ValueStep Nested(UserSource<TItem> source);

    /// <summary>The step that builds a collection of the target, each item mapped by the source's method, compiled now.</summary>
    /// <param name="source">The source being compiled.</param>
    /// <param name="builder">The name of the <see cref="CollectionMaps"/> method that builds the collection.</param>
    /// <param name="from">The type of the sequence on the stack.</param>
    public abstract ValueStep Elements(UserSource<TItem> source, string builder, Type from);
}

internal sealed class TargetOps<TItem, TTarget> : TargetOps<TItem>
{
    public override ValueStep Nested(UserSource<TItem> source) => new NestedStep<TItem, TTarget>(Method(source));

    public override ValueStep Elements(UserSource<TItem> source, string builder, Type from)
    {
        // An item as itself is no mapping, and needs no method for its own type.
        Func<TItem, TTarget> map = typeof(TTarget) == typeof(TItem) ? (Func<TItem, TTarget>)(object)new Func<TItem, TItem>(Same) : Method(source).Function;

        return new CollectionStep<TItem, TTarget>(
            typeof(CollectionMaps).GetMethod(builder)!.MakeGenericMethod(typeof(TItem), typeof(TTarget)), map, from);
    }

    /// <summary>The method, compiled now unless it is being compiled further out.</summary>
    private static SourceMethod<TItem, TTarget> Method(UserSource<TItem> source)
        => new(source.Source, source.Scope.Contains(typeof(TTarget)) ? null : source.Source.Create<TTarget>(source.Scope));

    private static TItem Same(TItem item) => item;
}
