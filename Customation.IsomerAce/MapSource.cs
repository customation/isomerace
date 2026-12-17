using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace Customation.IsomerAce;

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

    /// <summary>
    /// The values in the source's own order, for targets filled by position
    /// (tuples, single values). Null for a source without an order.
    /// </summary>
    public virtual IReadOnlyList<SourceValue>? Ordered => null;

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

    /// <summary>Emitted once, before any value is read.</summary>
    public virtual void EmitBegin(EmitContext context)
    {
    }
}

/// <summary>One value of a <see cref="MapSource"/>: a column, a member, a key.</summary>
internal abstract class SourceValue
{
    /// <summary>The type <see cref="EmitLoad"/> leaves on the stack.</summary>
    public abstract Type Type { get; }

    /// <summary>The value in words, to start an error message with: "Column 'Id' (Int32)".</summary>
    public abstract string Description { get; }

    /// <summary>Where the value comes in the source's reading order.</summary>
    public virtual int Order => 0;

    /// <summary>
    /// This value as the source would rather give it for a target of type
    /// <paramref name="wanted"/>. A source whose values have no type of their
    /// own (the fields of a text file) reads them as what is wanted, with no
    /// text in between; every other source gives the value as it is.
    /// </summary>
    public virtual SourceValue As(Type wanted) => this;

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
