using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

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

    /// <summary>Whether an item the source calls null is no value: the member can hold a null.</summary>
    private readonly bool _nullIsMissing;

    /// <summary>What the probe read, for the load to push.</summary>
    private LocalBuilder? _local;

    /// <summary>What the probe made of it, steps and all, where a step can give a null reference.</summary>
    private LocalBuilder? _stepped;

    public UserValue(UserSource<TItem> source, SourceValue<TItem> value, ValueRead? alternative = null, ValueStep[]? steps = null, bool nullIsMissing = false)
    {
        _source = source;
        _value = value;
        _alternative = alternative;
        _steps = steps ?? [];
        _nullIsMissing = nullIsMissing;
    }

    public override Type Type => _steps.Length > 0 ? _steps[^1].Type : _alternative?.Type ?? _value.Type;

    /// <summary>The types the caller can read the value as: its own, and those of its alternatives.</summary>
    public IEnumerable<Type> Types => [_value.Type, .. _value.Alternatives.Select(alternative => alternative.Type)];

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

    public override bool HasProbe => _value.Missing.Length > 0 || IsTry || LoadsReference || StepsGiveReference || _nullIsMissing;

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
            && _nullIsMissing == other._nullIsMissing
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

        if (_nullIsMissing)
        {
            // The item the value is, as the source tells null items: that is no value, whatever the steps would make of it.
            if (_local == null)
            {
                _local = il.DeclareLocal(_value.Type);
                EmitBase(context);
                il.Emit(OpCodes.Stloc, _local);
            }

            LocalBuilder item = _local;
            _source.EmitIsNull(context, () => il.Emit(OpCodes.Ldloc, item));
            il.Emit(OpCodes.Brtrue, skip);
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
    /// alternative read as exactly that; a conversion of the source to exactly
    /// that (also from a type to itself, or to a type it is assignable to); the
    /// value as it is; an open conversion of the source that gives a
    /// conversion to that type; an object the source fills value by value;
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

        IReadOnlyList<(Type From, Type To, Delegate Function)> converts = _source.Source.Converts;

        // Before the value as it is: a source that converts a type to itself, or to what it is assignable to, means it.
        // The sequence of its own items is the exception where it also converts an item to an item: the elements are then converted too.
        bool convertsItems = own == typeof(TItem) && wanted == typeof(IEnumerable<TItem>) && ConvertsItems(converts);

        foreach ((Type from, Type to, Delegate function) in converts)
        {
            if (from == own && to == wanted && !convertsItems)
            {
                return With(new ConvertStep(function, own, to));
            }
        }

        if (ValueConversion.IsAssignable(own, wanted))
        {
            return this;
        }

        if (_source.Open(own, wanted) is { } opened)
        {
            return With(new ConvertStep(opened, own, wanted));
        }

        if (own == typeof(TItem) && !_source.IsSingle(wanted) && CollectionMaps.Describe(typeof(IEnumerable<TItem>), wanted) == null)
        {
            return With(TargetOps<TItem>.For(wanted).Nested(_source));
        }

        if (Collection(own, wanted, converts) is { } collection)
        {
            return With(collection);
        }

        // What the caller registered for the two types comes before a way there through another.
        if (Conversions.HasCustom(own, wanted))
        {
            return this;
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

    /// <summary>Whether the source registered a conversion of an item to an item.</summary>
    private static bool ConvertsItems(IReadOnlyList<(Type From, Type To, Delegate Function)> converts)
    {
        foreach ((Type from, Type to, _) in converts)
        {
            if (from == typeof(TItem) && to == typeof(TItem))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The steps that turn a sequence of items into an array, list or set of
    /// <paramref name="wanted"/>'s element type, or a sequence of entries into a dictionary of its
    /// value type, each item mapped by the source itself; null when <paramref name="wanted"/> is
    /// none of those or the value is no such sequence and none of the conversions makes one.
    /// </summary>
    private ValueStep[]? Collection(Type own, Type wanted, IReadOnlyList<(Type From, Type To, Delegate Function)> converts)
    {
        if (CollectionMaps.Describe(typeof(IEnumerable<TItem>), wanted) is { } pair)
        {
            return Sequence(own, typeof(TItem), converts, out Delegate? function, out SequenceForm? form)
                ? Steps(function, own, form!, TargetOps<TItem>.For(pair.ToElement).Elements(_source, pair.Method, form!))
                : null;
        }

        if (CollectionMaps.DescribeDictionary(wanted) is { } entry)
        {
            Type entries = typeof(KeyValuePair<,>).MakeGenericType(entry.Key, typeof(TItem));

            return Sequence(own, entries, converts, out Delegate? function, out SequenceForm? form) || Opened(own, entries, out function, out form)
                ? Steps(function, own, form!, TargetOps<TItem>.For(entry.Value).Entries(_source, entry.Key, form!))
                : null;
        }

        return null;
    }

    /// <summary>The conversion that makes the sequence, if the value is not one, then the step that builds from it.</summary>
    private static ValueStep[] Steps(Delegate? function, Type own, SequenceForm form, ValueStep build)
        => function == null ? [build] : [new ConvertStep(function, own, form.Type), build];

    /// <summary>
    /// Finds the sequence of <paramref name="element"/>s the value of type <paramref name="own"/> is, or else the
    /// first conversion the source registered from it whose result is one.
    /// </summary>
    private static bool Sequence(
        Type own, Type element, IReadOnlyList<(Type From, Type To, Delegate Function)> converts, out Delegate? function, out SequenceForm? form)
    {
        function = null;
        form = SequenceForm.Of(own, element, held: true);

        if (form != null)
        {
            return true;
        }

        foreach ((Type from, Type to, Delegate convert) in converts)
        {
            if (from == own && SequenceForm.Of(to, element, held: false) is { } converted)
            {
                function = convert;
                form = converted;
                return true;
            }
        }

        return false;
    }

    /// <summary>The sequence of <paramref name="element"/>s an open conversion of the source gives, asked for it as an <see cref="IEnumerable{T}"/>.</summary>
    private bool Opened(Type own, Type element, out Delegate? function, out SequenceForm? form)
    {
        Type sequence = typeof(IEnumerable<>).MakeGenericType(element);
        function = _source.Open(own, sequence);
        form = function == null ? null : SequenceForm.Of(sequence, element, held: false);
        return form != null;
    }

    /// <summary>
    /// Where the item the value is can be one the source calls null and the member can hold a
    /// null, that item is no value. Not for an alternative, which is not read from the item, nor
    /// for the item itself as the whole of the source (its null test is made where the method starts).
    /// </summary>
    public override SourceValue NullIsMissing()
        => _source.Source.TestsNull && _alternative == null && _value.Kind != SourceValue<TItem>.ReadKind.Item && _value.Type == typeof(TItem)
            && !(_steps.Length == 1 && _steps[0].TestsNull)
            ? new UserValue<TItem>(_source, _value, null, _steps, nullIsMissing: true)
            : this;

    private UserValue<TItem> With(params ValueStep[] steps) => new(_source, _value, null, steps, _nullIsMissing);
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

    /// <summary>Whether the step itself finds out that the item it is given is null, and gives null for it.</summary>
    public virtual bool TestsNull => false;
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

    /// <summary>The method that maps an item to a class asks at its start whether the item is null; one that maps to a struct does not.</summary>
    public override bool TestsNull => !typeof(TTarget).IsValueType;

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
/// A sequence a struct <c>S</c> gives through its own <c>GetEnumerator()</c>, built into a collection by a
/// <see cref="CollectionMaps"/> method that is generic over the enumerator: the struct is not boxed, a struct
/// enumerator is not allocated and its calls are direct.
/// </summary>
/// <remarks>
/// Only what needs an empty evaluation stack is left out of the compiled method: the try block is in the helper.
/// </remarks>
/// <param name="from">The sequence.</param>
/// <param name="builder">The <see cref="CollectionMaps"/> method that builds it, closed over the enumerator and the element types.</param>
/// <param name="map">Maps one element, or the value of one entry.</param>
internal sealed class EnumeratorStep(SequenceForm from, MethodInfo builder, Delegate map) : ValueStep
{
    public override Type Type => builder.ReturnType;

    public override void Emit(EmitContext context)
    {
        ILGenerator il = context.IL;
        LocalBuilder sequence = il.DeclareLocal(from.Type);
        il.Emit(OpCodes.Stloc, sequence);

        // The count is read before the enumerator is taken: a count that throws then leaves nothing to dispose.
        LocalBuilder? count = null;

        if (from.Count != null)
        {
            count = il.DeclareLocal(typeof(int));
            il.Emit(OpCodes.Ldloca, sequence);
            il.Emit(OpCodes.Call, from.Count);
            il.Emit(OpCodes.Stloc, count);
        }

        il.Emit(OpCodes.Ldloca, sequence);
        il.Emit(OpCodes.Call, from.Enumerate!);

        if (count != null)
        {
            il.Emit(OpCodes.Ldloc, count);
        }
        else
        {
            il.Emit(OpCodes.Ldc_I4_M1);
        }

        context.EmitConstant(map, map.GetType());
        il.Emit(OpCodes.Call, builder);
    }

    public override bool SameAs(ValueStep other) => other is EnumeratorStep step && step.Builder == builder && step.From.Type == from.Type;

    private MethodInfo Builder => builder;

    private SequenceForm From => from;
}

/// <summary>
/// What a source's sequence of items (or of entries) is: an <see cref="IEnumerable{T}"/>, or a struct that
/// <c>foreach</c> takes and that is enumerated without boxing it or its enumerator.
/// </summary>
internal sealed class SequenceForm
{
    private SequenceForm(Type type, Type element)
    {
        Type = type;
        Element = element;
    }

    /// <summary>The type of the sequence on the stack.</summary>
    public Type Type { get; }

    /// <summary>The type of what it gives.</summary>
    public Type Element { get; }

    /// <summary>The public <c>GetEnumerator()</c> of a struct sequence; null for one that is an <see cref="IEnumerable{T}"/>.</summary>
    public MethodInfo? Enumerate { get; private init; }

    /// <summary>The type <see cref="Enumerate"/> gives, which implements <see cref="IEnumerator{T}"/> of <see cref="Element"/>.</summary>
    public Type? Enumerator { get; private init; }

    /// <summary>The getter of the public <c>int Count</c> of a struct sequence, if it has one.</summary>
    public MethodInfo? Count { get; private init; }

    /// <summary>
    /// The sequence of <paramref name="element"/>s a type is: a struct that <c>foreach</c> takes, else an
    /// <see cref="IEnumerable{T}"/>, which for a value that is held (not the result of a conversion) is any
    /// type assignable to it. Null when it is neither.
    /// </summary>
    /// <param name="type">The type of the sequence.</param>
    /// <param name="element">The type it gives.</param>
    /// <param name="held">Whether the value is one the source has, as opposed to what a conversion gives.</param>
    public static SequenceForm? Of(Type type, Type element, bool held)
    {
        if (type.IsValueType && Structure(type, element) is { } found)
        {
            return found;
        }

        Type sequence = typeof(IEnumerable<>).MakeGenericType(element);
        return (held ? sequence.IsAssignableFrom(type) : type == sequence) ? new SequenceForm(type, element) : null;
    }

    private static SequenceForm? Structure(Type type, Type element)
    {
        MethodInfo? enumerate = type.GetMethod("GetEnumerator", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);

        if (enumerate == null
            || enumerate.ReturnType == typeof(void)
            || enumerate.ReturnType.IsByRef
            || !typeof(IEnumerator<>).MakeGenericType(element).IsAssignableFrom(enumerate.ReturnType))
        {
            return null;
        }

        PropertyInfo? count = type.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance, null, typeof(int), Type.EmptyTypes, null);

        return new SequenceForm(type, element)
        {
            Enumerate = enumerate,
            Enumerator = enumerate.ReturnType,
            Count = count?.GetMethod is { IsPublic: true } getter ? getter : null,
        };
    }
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

    public TTarget Map(TItem item) => (_map ??= source.Create<TTarget>(new CompileScope()))(item);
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
    /// <param name="builder">The name of the collection, as <see cref="CollectionMaps.Describe"/> gives it: <c>ToList</c>, <c>ToArray</c> or <c>ToHashSet</c>.</param>
    /// <param name="from">The sequence of items on the stack.</param>
    public abstract ValueStep Elements(UserSource<TItem> source, string builder, SequenceForm from);

    /// <summary>The step that builds a dictionary of the target from a sequence of entries, each value mapped by the source's method, compiled now.</summary>
    /// <param name="source">The source being compiled.</param>
    /// <param name="key">The type of the dictionary's keys.</param>
    /// <param name="from">The sequence of entries on the stack.</param>
    public abstract ValueStep Entries(UserSource<TItem> source, Type key, SequenceForm from);
}

internal sealed class TargetOps<TItem, TTarget> : TargetOps<TItem>
{
    public override ValueStep Nested(UserSource<TItem> source) => new NestedStep<TItem, TTarget>(Method(source));

    public override ValueStep Elements(UserSource<TItem> source, string builder, SequenceForm from)
        => from.Enumerate == null
            ? new CollectionStep<TItem, TTarget>(
                typeof(CollectionMaps).GetMethod("Map" + builder)!.MakeGenericMethod(typeof(TItem), typeof(TTarget)), Map(source), from.Type)
            : new EnumeratorStep(
                from, typeof(CollectionMaps).GetMethod("Each" + builder)!.MakeGenericMethod(from.Enumerator!, typeof(TItem), typeof(TTarget)), Map(source));

    public override ValueStep Entries(UserSource<TItem> source, Type key, SequenceForm from)
        => from.Enumerate == null
            ? new CollectionStep<TItem, TTarget>(
                typeof(CollectionMaps).GetMethod(nameof(CollectionMaps.MapToDictionary))!.MakeGenericMethod(key, typeof(TItem), typeof(TTarget)), Map(source), from.Type)
            : new EnumeratorStep(
                from,
                typeof(CollectionMaps).GetMethod(nameof(CollectionMaps.EachToDictionary))!.MakeGenericMethod(from.Enumerator!, key, typeof(TItem), typeof(TTarget)),
                Map(source));

    /// <summary>The method that makes one element or one value of an entry; an item as itself is no mapping, and needs no method for its own type.</summary>
    private static Func<TItem, TTarget> Map(UserSource<TItem> source)
        => typeof(TTarget) == typeof(TItem) ? (Func<TItem, TTarget>)(object)Own(source) : ElementMethod(source);

    /// <summary>
    /// The method that makes one element. A single value (a number, a string, a
    /// list of them) is made by a method that does not report its failure: the
    /// collection says which element it was, and the member's read reports that.
    /// An object's method reports its own, naming the member that failed.
    /// </summary>
    private static Func<TItem, TTarget> ElementMethod(UserSource<TItem> source)
        => source.IsSingle(typeof(TTarget)) && !source.Scope.Contains(typeof(TTarget))
            ? source.Source.CreateElement<TTarget>(source.Scope)
            : Method(source).Function;

    /// <summary>The method, compiled now unless it is being compiled further out.</summary>
    private static SourceMethod<TItem, TTarget> Method(UserSource<TItem> source)
        => new(source.Source, source.Scope.Contains(typeof(TTarget)) ? null : source.Source.Create<TTarget>(source.Scope));

    /// <summary>What an element that is an item becomes: the source's own exact conversion of an item to an item, else itself.</summary>
    private static Func<TItem, TItem> Own(UserSource<TItem> source)
    {
        foreach ((Type from, Type to, Delegate function) in source.Source.Converts)
        {
            if (from == typeof(TItem) && to == typeof(TItem))
            {
                return (Func<TItem, TItem>)function;
            }
        }

        return Same;
    }

    private static TItem Same(TItem item) => item;
}
