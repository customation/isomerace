using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>How the engine reads one value from a reader: a call that takes the reader and leaves the value on the stack.</summary>
/// <param name="type">The type of the value.</param>
internal abstract class ReaderRead(Type type)
{
    /// <summary>The type <see cref="Emit"/> leaves on the stack.</summary>
    public Type Type => type;

    /// <summary>Pushes the value read, with the reader (argument 1 of the compiled method) on the first token of it.</summary>
    public abstract void Emit(EmitContext context);

    /// <summary>Whether both read a value in the same way, so that one read serves both.</summary>
    public abstract bool SameAs(ReaderRead other);

    /// <summary>Whether the value read comes from a method that tests for null itself, and gives null for it.</summary>
    public virtual bool TestsNull => false;

    /// <summary>The reader (argument 1) as every call takes it.</summary>
    protected static void LoadReader(EmitContext context) => context.IL.Emit(OpCodes.Ldarg_1);
}

/// <summary>A read the source registered, called directly where it can be.</summary>
internal sealed class DirectRead(Delegate read, Type type) : ReaderRead(type)
{
    public override void Emit(EmitContext context) => DelegateCall.Emit(context, read, () => LoadReader(context));

    public override bool SameAs(ReaderRead other) => other is DirectRead direct && read.Equals(direct.Read);

    private Delegate Read => read;
}

/// <summary>An object or a collection read by a method of its own, which is there already.</summary>
internal sealed class MethodRead(Delegate method, Type type) : ReaderRead(type)
{
    public override void Emit(EmitContext context) => DelegateCall.Emit(context, method, () => LoadReader(context));

    public override bool SameAs(ReaderRead other) => other is MethodRead or HeldRead && other.Type == Type;

    public override bool TestsNull => !Type.IsValueType;
}

/// <summary>
/// An object or a collection read by a method that is being compiled further out, because the type
/// contains itself: the method is looked up when it is first called.
/// </summary>
internal sealed class HeldRead(ReaderMethod holder, Type type, Type delegateType) : ReaderRead(type)
{
    private static readonly MethodInfo Get = typeof(ReaderMethod).GetMethod(nameof(ReaderMethod.Get))!;

    public override void Emit(EmitContext context)
    {
        ILGenerator il = context.IL;
        context.EmitConstant(holder, typeof(ReaderMethod));
        il.Emit(OpCodes.Call, Get);
        il.Emit(OpCodes.Castclass, delegateType);
        LoadReader(context);
        il.Emit(OpCodes.Callvirt, delegateType.GetMethod("Invoke")!);
    }

    public override bool SameAs(ReaderRead other) => other is MethodRead or HeldRead && other.Type == Type;

    public override bool TestsNull => !Type.IsValueType;
}

/// <summary>The source's method for one target type, held by the code that calls it, and found when it is first called.</summary>
internal sealed class ReaderMethod(ReaderSource source, Type target)
{
    private Delegate? _method;

    public Delegate Get() => _method ??= source.MethodFor(target);
}

/// <summary>What a compiled method says when a failure leaves it: the place of an element, the key of an entry.</summary>
internal static class ReaderFailures
{
    private static string TypeName(Type type)
        => Nullable.GetUnderlyingType(type) is Type core ? core.Name + "?" : type.Name;

    /// <summary>What to throw for an element that could not be read; null for a failure that has been reported already, which passes as it is.</summary>
    public static Exception? Element(Exception error, int index, Type element)
        => UserReports.IsReported(error)
            ? null
            : new InvalidOperationException($"The element at index {index} could not be read as {TypeName(element)}: {error.Message}", error);

    /// <summary>What to throw for an entry that could not be read; null for a failure that has been reported already.</summary>
    public static Exception? Entry(Exception error, bool read, string? key, Type value)
        => UserReports.IsReported(error)
            ? null
            : new InvalidOperationException(
                read
                    ? $"The entry '{key}' could not be read as {TypeName(value)}: {error.Message}"
                    : $"The entries could not be read: {error.Message}",
                error);

    /// <summary>
    /// What to throw for a failure that leaves the method a reading starts at: a value the source refused,
    /// or a collection that could not be read, is reported as "Order could not be read" and what was wrong.
    /// Null for a failure that has been reported already.
    /// </summary>
    public static Exception? Root(IUserFailures source, Exception error, Type target)
        => error is ItemRefusedException refusal
            ? UserReports.Refused(source, refusal, target)
            : UserReports.IsReported(error)
                ? null
                : UserReports.Failed(source, error, $"{Routes.Name(target)} could not be read");
}
