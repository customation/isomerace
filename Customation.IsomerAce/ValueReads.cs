using System.Reflection;
using System.Reflection.Emit;

namespace Customation.IsomerAce;

/// <summary>An argument fixed when a value is described: a key, an offset. Compared by what it holds.</summary>
internal abstract class ValueArgument
{
    public abstract bool SameAs(ValueArgument other);

    public abstract int Hash();

    /// <summary>Pushes the argument, as its own type.</summary>
    public abstract void Emit(EmitContext context);
}

/// <remarks>
/// The compiled method holds this object among its constants and reads the
/// argument from its field. A struct held as a constant by itself would be
/// boxed, and taking it out of the box is a call for each value read.
/// </remarks>
internal sealed class ValueArgument<T>(T value) : ValueArgument
{
    private static readonly FieldInfo HeldField = typeof(ValueArgument<T>).GetField(nameof(Held))!;

    public readonly T Held = value;

    public override bool SameAs(ValueArgument other)
        => other is ValueArgument<T> same && EqualityComparer<T>.Default.Equals(Held, same.Held);

    public override int Hash() => Held is null ? 0 : EqualityComparer<T>.Default.GetHashCode(Held);

    public override void Emit(EmitContext context)
    {
        context.EmitConstant(this, typeof(ValueArgument<T>));
        context.IL.Emit(OpCodes.Ldfld, HeldField);
    }
}

/// <summary>
/// One call a source's value is made of: a function of the item, with the
/// argument that was given with it, if any. A read gives the value, a check
/// says whether it is missing.
/// </summary>
/// <param name="function">A <c>Func</c> or a <see cref="TryRead{TItem, T}"/>.</param>
/// <param name="type">What the function gives: the value's type, or bool for a check.</param>
/// <param name="argument">What is passed after the item; null for a function without one.</param>
internal sealed class ValueRead(Delegate function, Type type, ValueArgument? argument)
{
    public Delegate Function => function;

    public Type Type => type;

    public ValueArgument? Argument => argument;

    /// <summary>Whether both are the same call: the same function, and an equal argument.</summary>
    public bool SameAs(ValueRead other)
        => function.Equals(other.Function)
            && (argument == null ? other.Argument == null : other.Argument != null && argument.SameAs(other.Argument));

    public int Hash() => HashCode.Combine(function, argument?.Hash() ?? 0);

    /// <summary>
    /// Emits the call with the item (<c>ldarg.1</c>) and the argument in front
    /// of what <paramref name="rest"/> pushes. The result is left on the stack.
    /// </summary>
    /// <param name="context">What is emitted into.</param>
    /// <param name="rest">Pushes what follows the argument: the address of an out parameter.</param>
    public void Emit(EmitContext context, Action? rest = null)
    {
        ILGenerator il = context.IL;

        DelegateCall.Emit(context, function, () =>
        {
            il.Emit(OpCodes.Ldarg_1);

            argument?.Emit(context);

            rest?.Invoke();
        });
    }
}

/// <summary>
/// Calls a delegate from emitted code: the method it stands for where that is
/// safe, else the delegate itself.
/// </summary>
/// <remarks>
/// A call of the method is one the JIT can inline; a call of the delegate is
/// an indirect call through it. The method is called when the delegate has
/// exactly one target and the method is an ordinary one that takes what the
/// delegate takes: a static method, an instance method of a class, or a
/// static method closed over its first argument (an extension method made a
/// delegate). Anything else is called through <c>Invoke</c>: several targets,
/// a method of a struct, a method made at run time, an open instance method.
/// </remarks>
internal static class DelegateCall
{
    private enum Shape
    {
        /// <summary>Through the delegate.</summary>
        Invoke,

        /// <summary>A static method; the delegate has no target.</summary>
        Static,

        /// <summary>An instance method of the delegate's target, an object of a class.</summary>
        Instance,

        /// <summary>A static method that takes the delegate's target first.</summary>
        Closed,
    }

    /// <summary>Emits the call, with the arguments that <paramref name="arguments"/> pushes.</summary>
    /// <param name="context">What is emitted into.</param>
    /// <param name="function">The delegate to call.</param>
    /// <param name="arguments">Pushes the arguments the delegate takes, in order.</param>
    public static void Emit(EmitContext context, Delegate function, Action arguments)
    {
        ILGenerator il = context.IL;
        MethodInfo invoke = function.GetType().GetMethod("Invoke")!;
        MethodInfo method = function.Method;

        switch (ShapeOf(function, method, invoke))
        {
            case Shape.Static:
                arguments();
                il.Emit(OpCodes.Call, method);
                break;

            case Shape.Instance:
                context.EmitConstant(function.Target!, method.DeclaringType!);
                arguments();
                il.Emit(method.IsVirtual && !method.IsFinal ? OpCodes.Callvirt : OpCodes.Call, method);
                break;

            case Shape.Closed:
                context.EmitConstant(function.Target!, method.GetParameters()[0].ParameterType);
                arguments();
                il.Emit(OpCodes.Call, method);
                break;

            default:
                context.EmitConstant(function, function.GetType());
                arguments();
                il.Emit(OpCodes.Callvirt, invoke);
                break;
        }
    }

    private static Shape ShapeOf(Delegate function, MethodInfo method, MethodInfo invoke)
    {
        // A method made at run time has no declaring type; one that is generic and open cannot be called.
        if (method.DeclaringType == null
            || method is DynamicMethod
            || method.ContainsGenericParameters
            || method.ReturnType != invoke.ReturnType
            || function.GetInvocationList().Length != 1)
        {
            return Shape.Invoke;
        }

        ParameterInfo[] takes = method.GetParameters();
        ParameterInfo[] given = invoke.GetParameters();
        object? target = function.Target;

        if (method.IsStatic)
        {
            if (target == null)
            {
                return SameTypes(takes, 0, given) ? Shape.Static : Shape.Invoke;
            }

            return takes.Length == given.Length + 1
                && !takes[0].ParameterType.IsValueType
                && !takes[0].ParameterType.IsByRef
                && takes[0].ParameterType.IsInstanceOfType(target)
                && SameTypes(takes, 1, given)
                    ? Shape.Closed
                    : Shape.Invoke;
        }

        // A struct is boxed in the delegate: a call on the box would change the box, not the struct.
        return target != null && !target.GetType().IsValueType && SameTypes(takes, 0, given)
            ? Shape.Instance
            : Shape.Invoke;
    }

    /// <summary>Whether the method's parameters from <paramref name="first"/> on are exactly the delegate's.</summary>
    private static bool SameTypes(ParameterInfo[] takes, int first, ParameterInfo[] given)
    {
        if (takes.Length - first != given.Length)
        {
            return false;
        }

        for (int i = 0; i < given.Length; i++)
        {
            if (takes[first + i].ParameterType != given[i].ParameterType)
            {
                return false;
            }
        }

        return true;
    }
}
