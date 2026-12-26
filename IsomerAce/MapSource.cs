using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>
/// What a mapper reads from, as far as it is known when the mapper is
/// generated: a result's columns, the members of a class, the keys of a
/// dictionary. One instance serves one compilation.
/// </summary>
/// <remarks>
/// <para>
/// This is the contract between the engine and its sources. The engine decides
/// what a target is built from (<see cref="Planner"/>) and writes the method
/// (<see cref="PlanEmitter"/>, <see cref="PlanExpressions"/>). A source only
/// says which values it has and emits the code that reads one. A new kind of
/// source is therefore written once and works with everything the engine does.
/// </para>
/// <para>
/// A source can be general or tuned. For database results there is one that
/// reads any record through its interface, one that does the same job for a
/// single reader class with calls bound to that class, and one for the rows
/// of a table. All must give the same results: only the speed may differ.
/// </para>
/// </remarks>
internal abstract class MapSource
{
    /// <summary>What the values are, for error messages: "the result's columns".</summary>
    public abstract string Description { get; }

    /// <summary>The value the first usable one of <paramref name="names"/> refers to, or null.</summary>
    public abstract SourceValue? Find(IEnumerable<string> names);

    /// <summary>The value for a member of an object that is built from prefixed values, under its full names: as <see cref="Find"/>.</summary>
    public virtual SourceValue? FindInside(IEnumerable<string> names) => Find(names);

    /// <summary>
    /// Whether <paramref name="value"/>, which <see cref="Find"/> gave, is known to be missing: the source gives a
    /// value for every name, and has the key for some. An object can then be built from prefixed values in its place.
    /// </summary>
    public virtual bool Lacks(SourceValue value) => false;

    /// <summary>
    /// The values in the source's own order, for targets filled by position
    /// (tuples, single values). Null for a source without an order.
    /// </summary>
    public virtual IReadOnlyList<SourceValue>? Ordered => null;

    /// <summary>The value a type that is one value is made from: the first of <see cref="Ordered"/>.</summary>
    public virtual SourceValue? First => Ordered?[0];

    /// <summary>
    /// The values with the names they are written under, in the source's own
    /// order, for a target that writes what a source holds. Null for a source
    /// that cannot say before an item is read.
    /// </summary>
    public virtual IReadOnlyList<(string Name, SourceValue Value)>? Named => null;

    /// <summary>
    /// The values inside <paramref name="value"/>, which is an object, read
    /// from the same item: its members under their own names. Null for a
    /// source that cannot read them, and for a value that is no object.
    /// </summary>
    /// <param name="value">One of the source's values.</param>
    public virtual IReadOnlyList<(string Name, SourceValue Value)>? Inside(SourceValue value) => null;

    /// <summary>
    /// Whether <paramref name="target"/> is made from one value of this
    /// source, and not member by member.
    /// </summary>
    public abstract bool IsSingle(Type target);

    /// <summary>The one value a single-value target is made from.</summary>
    public abstract SourceValue Single(Type target);

    /// <summary>
    /// <see cref="IsSingle"/> for a type that is made from one value (<see cref="TargetBinding.IsOneValue"/>). A
    /// type that is its text has constructors too, and is built by one from values of its parameters' names where
    /// more than the one value has such a name (a version from columns named major and minor), or where the
    /// one value cannot be read as it: an address from the bytes of a column named address.
    /// </summary>
    /// <param name="target">What is to be made.</param>
    /// <param name="converts">Whether the one value can be read as <paramref name="target"/>; asked only for such a type.</param>
    protected bool IsOneValue(Type target, Func<bool> converts)
    {
        if (!TargetBinding.IsOneValue(target))
        {
            return false;
        }

        if ((TargetBinding.IsScalar(target) && !TextTypes.HasParts(target)) || Nullable.GetUnderlyingType(target) != null)
        {
            return true;
        }

        List<SourceValue> found = [];
        TargetConstructor? constructor = TargetBinding.UsableConstructor(target, [], names =>
        {
            if (Find(names) is not { } value)
            {
                return -1;
            }

            found.Add(value);
            return found.Count - 1;
        }, null, byMembers: false, null, (parameter, index) => Planner.Fits(parameter, found[index]));

        if (constructor is not { Parameters.Length: > 0 })
        {
            return true;
        }

        SourceValue[] taken = [.. constructor.SourceIndexes.Where(index => index >= 0).Select(index => found[index])];
        bool fits = constructor.Parameters.Zip(constructor.SourceIndexes, (parameter, index) => index < 0 || Planner.Fits(parameter, found[index]) > 0).All(fit => fit);

        return converts() && !(fits && Array.Exists(taken, value => !Equals(value, First)));
    }

    /// <summary>
    /// Whether a target member that is an object may be built from the values
    /// named with its name in front: Customer from CustomerName, CustomerId.
    /// </summary>
    public virtual bool HasPrefixedValues => true;

    /// <summary>
    /// Whether many items of this source can be folded into fewer objects:
    /// a collection member takes one element per item, and items with the
    /// same key are one object. True for what a join gives in any form:
    /// rows, flat objects, and dictionaries that are known to be alike.
    /// </summary>
    public virtual bool Folds => false;

    /// <summary>
    /// Whether a value can be read only once, and the values only in their
    /// order (a reader in sequential mode). The engine then reads in
    /// <see cref="SourceValue.Order"/> and gives a value to one member only
    /// when it builds nested objects.
    /// </summary>
    public virtual bool ReadsInOrder => false;

    /// <summary>
    /// How a failing read is reported, for a source that wants to say which
    /// value and member it was: a static method
    /// <c>Exception Report(Exception error, int step, object?[] constants)</c>
    /// that returns what to throw. <see cref="PlanEmitter.Describe"/> turns
    /// the last two arguments into words. Null to let errors pass as they
    /// are; a reporter costs a try block around the method.
    /// </summary>
    public virtual MethodInfo? FailureReporter => null;

    /// <summary>
    /// What the failure reporter needs besides the descriptions, for a
    /// reporter that is a static method and so cannot hold it. It is the
    /// second of the compiled method's constants, and the reporter reads it
    /// from <c>constants[1]</c>. Null for a reporter that needs nothing.
    /// </summary>
    public virtual object? ReporterState => null;

    /// <summary>Whether the source argument as a whole can be null; the method then returns the default.</summary>
    public virtual bool CanBeNull => false;

    /// <summary>
    /// What a missing value does to a member. False: the member keeps what the
    /// constructor gave it, as for a null column. True: the member is set to
    /// its type's default, as when one object is copied to another and the
    /// copy must not keep what the original does not have.
    /// </summary>
    public virtual bool AssignsDefaultWhenMissing => false;

    /// <summary>
    /// Whether the source has a null test of its own for an item, which
    /// <see cref="EmitIsNull"/> emits. False: a null reference is the only null item.
    /// </summary>
    public virtual bool TestsNull => false;

    /// <summary>Pushes whether the item (argument 1 of the compiled method) is null by the source's own test.</summary>
    public virtual void EmitIsNull(EmitContext context) => throw new NotSupportedException();

    /// <summary>
    /// Whether the source may refuse an item that an object is to be built from,
    /// which <see cref="EmitRefusal"/> emits.
    /// </summary>
    public virtual bool RefusesItems => false;

    /// <summary>Pushes the text that says why the item (argument 1 of the compiled method) is refused, or null.</summary>
    public virtual void EmitRefusal(EmitContext context) => throw new NotSupportedException();

    /// <summary>
    /// The method that creates a target, as the root of a mapping sees it: a source that refuses an
    /// item at the root says so as "Order could not be read" and the reason, where the method itself
    /// can only throw the refusal for the method that called it to name the member.
    /// </summary>
    /// <param name="map">The method compiled for this source.</param>
    public virtual Func<TSource, TTarget> Rooted<TSource, TTarget>(Func<TSource, TTarget> map) => map;

    /// <summary>
    /// Whether the source has its own say in which members of a target are read and under
    /// which names (<see cref="NamesOf"/>). False: every member, under the names the engine has.
    /// </summary>
    public virtual bool NamesMembers => false;

    /// <summary>
    /// The names a member of a target is looked for under, best first, in place of
    /// <paramref name="names"/>; empty for a member that is not read from this source.
    /// Asked while the plan is made, never for an item.
    /// </summary>
    /// <param name="member">The property or field.</param>
    /// <param name="names">The names the engine has for it.</param>
    public virtual string[] NamesOf(MemberInfo member, string[] names) => names;

    /// <summary>Emitted once, before any value is read.</summary>
    public virtual void EmitBegin(EmitContext context)
    {
    }

    /// <summary>
    /// Whether the source reads the values of an object ahead of the body that builds it
    /// (<see cref="EmitReads"/>): a source whose values arrive in the order it meets them, and
    /// can be read once, as they arrive.
    /// </summary>
    public virtual bool ReadsAhead => false;

    /// <summary>
    /// Emitted for an object, after the method's try block is opened and before the body that
    /// constructs it and assigns its members. The values of the plan are read here, into
    /// locals that the source's own values load and probe in the body.
    /// </summary>
    /// <param name="context">What is emitted into.</param>
    /// <param name="plan">The object to be built.</param>
    /// <param name="notes">How to say, for the failure reporter, what is being read.</param>
    public virtual void EmitReads(EmitContext context, ObjectPlan plan, StepNotes notes) => throw new NotSupportedException();
}

/// <summary>What <see cref="MapSource.EmitReads"/> can say about the step the compiled method is at.</summary>
/// <param name="Read">Emits that the value of the plan is being read, as the body does when it reads it.</param>
/// <param name="Text">Reserves a description and gives what emits that it is the step the method is at.</param>
internal readonly record struct StepNotes(Action<ReadPlan> Read, Func<string, Action> Text);

/// <summary>One value of a <see cref="MapSource"/>: a column, a member, a key.</summary>
internal abstract class SourceValue
{
    /// <summary>The type <see cref="EmitLoad"/> leaves on the stack.</summary>
    public abstract Type Type { get; }

    /// <summary>The value in words, to start an error message with: "Column 'Id' (Int32)".</summary>
    public abstract string Description { get; }

    /// <summary>Where the value comes in the source's reading order.</summary>
    public virtual int Order => 0;

    /// <summary>The property or field the value is, when it is a member of an object; null for a column, a key or a value a source of one's own gives.</summary>
    public virtual MemberInfo? Member => null;

    /// <summary>
    /// This value as the source would rather give it for a target of type
    /// <paramref name="wanted"/>. A source whose values have no type of their
    /// own (the fields of a text file) reads them as what is wanted, with no
    /// text in between; every other source gives the value as it is.
    /// </summary>
    public virtual SourceValue As(Type wanted) => this;

    /// <summary>
    /// This value, where a null item the source reads it from means that there is no
    /// value: for a member whose type has a null. Called after <see cref="As"/>; the
    /// value as it is for every source that has no null items of its own.
    /// </summary>
    public virtual SourceValue NullIsMissing() => this;

    /// <summary>
    /// Whether the loaded value can itself be null (a reference, or a
    /// nullable). False when <see cref="EmitProbe"/> has ruled that out.
    /// </summary>
    public abstract bool CanBeNull { get; }

    /// <summary>Whether <see cref="EmitProbe"/> emits anything.</summary>
    public virtual bool HasProbe => false;

    /// <summary>
    /// Branches to <paramref name="skip"/> when there is no value to load: the
    /// column is null, an object on the way to the member is null, the key is
    /// missing. Leaves the stack as it found it. Emits nothing for a value
    /// that is always there.
    /// </summary>
    public virtual void EmitProbe(EmitContext context, Label skip)
    {
    }

    /// <summary>Pushes the value as <see cref="Type"/>. Follows <see cref="EmitProbe"/>.</summary>
    public abstract void EmitLoad(EmitContext context);

    /// <summary>
    /// Whether the value can also be had as an object whose class is only
    /// known at run time. Used when <see cref="Type"/> has no conversion to
    /// the target: the conversion is then chosen per value.
    /// </summary>
    public virtual bool HasBoxedForm => false;

    /// <summary>Pushes the value as an object. Follows <see cref="EmitProbe"/>.</summary>
    public virtual void EmitLoadBoxed(EmitContext context) => throw new NotSupportedException();

    /// <summary>
    /// The value as an expression on <paramref name="source"/>, for mappings
    /// that are handed to a query provider. Null when the value cannot be
    /// written as one.
    /// </summary>
    public virtual Expression? ToExpression(Expression source) => null;

    /// <summary>
    /// Why <see cref="ToExpression"/> gives nothing, as an exception to throw.
    /// </summary>
    public virtual Exception NoExpression(string target)
        => new NotSupportedException($"{Description} cannot be used for {target} in a query.");
}

/// <summary>What a source or the engine emits into: the method body and its constants.</summary>
internal sealed class EmitContext(ILGenerator il)
{
    private readonly List<object?> _constants = [];

    public ILGenerator IL => il;

    /// <summary>The constants the compiled method is bound to, as its argument 0.</summary>
    public object?[] Constants() => [.. _constants];

    /// <summary>Reserves a slot among the constants and returns its index.</summary>
    public int Reserve(object? value)
    {
        _constants.Add(value);
        return _constants.Count - 1;
    }

    /// <summary>Pushes a value that exists now, at generation time, as <paramref name="type"/>.</summary>
    public void EmitConstant(object value, Type type)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, Reserve(value));
        il.Emit(OpCodes.Ldelem_Ref);
        il.Emit(OpCodes.Unbox_Any, type);
    }
}
