using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>
/// The methods a <see cref="ReaderSource"/> compiles that are loops over the reader and nothing else:
/// lists, arrays, sets and dictionaries of what the source reads, and the method a reading starts at.
/// </summary>
/// <remarks>
/// They are emitted, and not written as helpers, because the type of the reader is only known when the
/// source is made: a helper would have to be generic over a type that may be a ref struct, which
/// no runtime this library runs on allows. Each is a method of its own, whose only try block is the one
/// around the loop, at statement level.
/// </remarks>
internal static class ReaderLoops
{
    private static readonly MethodInfo Refuse = typeof(PlanEmitter).GetMethod(nameof(PlanEmitter.Refuse))!;
    private static readonly MethodInfo Element = typeof(ReaderFailures).GetMethod(nameof(ReaderFailures.Element))!;
    private static readonly MethodInfo Entry = typeof(ReaderFailures).GetMethod(nameof(ReaderFailures.Entry))!;
    private static readonly MethodInfo RootFailure = typeof(ReaderFailures).GetMethod(nameof(ReaderFailures.Root))!;

    /// <summary>The kinds of collection a source builds, and what each is made of.</summary>
    private enum Kind
    {
        None,
        List,
        Set,
        Array,
        Dictionary,
    }

    /// <summary>Whether a type is a list, array, set or dictionary that a reader source builds, or one it is asked to and cannot.</summary>
    public static bool IsCollection(Type type)
        => type != typeof(string) && !type.IsPointer && !type.IsByRef && (KindOf(type, out _) != Kind.None || type.IsArray || CollectionMaps.ElementType(type) != null);

    private static Kind KindOf(Type type, out Type element)
    {
        element = typeof(void);

        if (CollectionMaps.DescribeDictionary(type) is { } entry)
        {
            element = entry.Value;
            return entry.Key == typeof(string) ? Kind.Dictionary : Kind.None;
        }

        if (CollectionMaps.Describe(typeof(IEnumerable<object>), type) is not { } list)
        {
            return Kind.None;
        }

        element = list.ToElement;

        return list.Method switch
        {
            nameof(CollectionMaps.ToArray) => type.GetArrayRank() == 1 ? Kind.Array : Kind.None,
            nameof(CollectionMaps.ToHashSet) => Kind.Set,
            _ => Kind.List,
        };
    }

    /// <summary>Says why a collection cannot be read by a source that has not registered what it needs, or is of a kind that is not built.</summary>
    public static void Check(ReaderSource source, Type type)
    {
        switch (KindOf(type, out _))
        {
            case Kind.None:
                throw new CannotReadException($"{Routes.Name(type)} cannot be read from {source.Description}: lists, arrays, sets and dictionaries with text keys are built, and no other collection.");
            case Kind.Dictionary:
                _ = source.EntriesBegin;
                break;
            default:
                _ = source.ItemsBegin;
                break;
        }
    }

    /// <summary>Whether the method for a target reports what it refuses and what fails in it as the root of a reading: an object or a collection.</summary>
    public static bool NeedsRoot(ReaderSource source, Type target)
    {
        Type core = Nullable.GetUnderlyingType(target) ?? target;
        return IsCollection(target) && source.Direct(core) == null || !source.IsSingle(target);
    }

    /// <summary>
    /// <c>T Root(object[] constants, ref TReader reader)</c> that calls <paramref name="inner"/> and
    /// reports a value it refused, or a failure that nothing has reported yet, as "Order could not be read".
    /// </summary>
    public static Delegate Root(ReaderSource source, Delegate inner, Type target)
    {
        DynamicMethod method = new($"Root{target.Name}", target, [typeof(object?[]), source.ReaderType.MakeByRefType()],
            typeof(PlanEmitter).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        EmitContext context = new(il);
        LocalBuilder result = il.DeclareLocal(target);
        LocalBuilder error = il.DeclareLocal(typeof(Exception));
        LocalBuilder thrown = il.DeclareLocal(typeof(Exception));
        Label throwIt = il.DefineLabel();

        il.BeginExceptionBlock();
        DelegateCall.Emit(context, inner, () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Stloc, result);
        il.BeginCatchBlock(typeof(Exception));
        il.Emit(OpCodes.Stloc, error);
        context.EmitConstant(source, typeof(IUserFailures));
        il.Emit(OpCodes.Ldloc, error);
        ReaderMapSource.LoadType(il, target);
        il.Emit(OpCodes.Call, RootFailure);
        il.Emit(OpCodes.Stloc, thrown);
        il.Emit(OpCodes.Ldloc, thrown);
        il.Emit(OpCodes.Brtrue, throwIt);
        il.Emit(OpCodes.Rethrow);
        il.MarkLabel(throwIt);
        il.Emit(OpCodes.Ldloc, thrown);
        il.Emit(OpCodes.Throw);
        il.EndExceptionBlock();
        il.Emit(OpCodes.Ldloc, result);
        il.Emit(OpCodes.Ret);

        return method.CreateDelegate(source.ReadType(target), context.Constants());
    }

    /// <summary>
    /// The method that reads a list, array, set or dictionary of what the source reads. In C# terms, for a list:
    /// <code>
    /// if (isNull(ref reader)) return null;
    /// PlanEmitter.Refuse(begin(ref reader));
    /// result = new List&lt;T&gt;(); index = 0;
    /// try { while (next(ref reader)) { result.Add(element); index++; } }
    /// catch (Exception e) { throw ReaderFailures.Element(e, index, typeof(T)) ?? rethrow; }
    /// return result;
    /// </code>
    /// where <c>element</c> is the read of one element, null where the element is null and its type has a null.
    /// </summary>
    public static Delegate Collection(ReaderSource source, Type target, CompileScope scope)
    {
        Check(source, target);
        Kind kind = KindOf(target, out Type element);
        DynamicMethod method = new($"Read{target.Name}", target, [typeof(object?[]), source.ReaderType.MakeByRefType()],
            typeof(PlanEmitter).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        EmitContext context = new(il);
        Type core = Nullable.GetUnderlyingType(element) ?? element;
        ReaderRead read = source.ReadOf(core, scope);

        // A collection has a null: a null value is null, and is not asked what it holds.
        Label present = il.DefineLabel();
        DelegateCall.Emit(context, source.NullCall, () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Brfalse, present);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
        il.MarkLabel(present);

        DelegateCall.Emit(context, kind == Kind.Dictionary ? source.EntriesBegin : source.ItemsBegin, () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Call, Refuse);

        LocalBuilder index = il.DeclareLocal(typeof(int));
        LocalBuilder error = il.DeclareLocal(typeof(Exception));
        LocalBuilder thrown = il.DeclareLocal(typeof(Exception));
        LocalBuilder result;
        LocalBuilder? key = null;
        LocalBuilder? entered = null;

        switch (kind)
        {
            case Kind.Array:
                result = il.DeclareLocal(element.MakeArrayType());
                il.Emit(OpCodes.Ldc_I4_4);
                il.Emit(OpCodes.Newarr, element);
                il.Emit(OpCodes.Stloc, result);
                break;

            case Kind.Dictionary:
                result = il.DeclareLocal(typeof(Dictionary<,>).MakeGenericType(typeof(string), element));
                il.Emit(OpCodes.Newobj, result.LocalType.GetConstructor(Type.EmptyTypes)!);
                il.Emit(OpCodes.Stloc, result);
                key = il.DeclareLocal(typeof(string));
                entered = il.DeclareLocal(typeof(bool));
                break;

            default:
                result = il.DeclareLocal((kind == Kind.Set ? typeof(HashSet<>) : typeof(List<>)).MakeGenericType(element));
                il.Emit(OpCodes.Newobj, result.LocalType.GetConstructor(Type.EmptyTypes)!);
                il.Emit(OpCodes.Stloc, result);
                break;
        }

        Label loop = il.DefineLabel();
        Label end = il.DefineLabel();
        Label throwIt = il.DefineLabel();

        il.BeginExceptionBlock();
        il.MarkLabel(loop);

        if (kind == Kind.Dictionary)
        {
            DelegateCall.Emit(context, source.EntriesNext, () => il.Emit(OpCodes.Ldarg_1));
            il.Emit(OpCodes.Stloc, key!);
            il.Emit(OpCodes.Ldloc, key!);
            il.Emit(OpCodes.Brfalse, end);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stloc, entered!);
        }
        else
        {
            DelegateCall.Emit(context, source.ItemsNext, () => il.Emit(OpCodes.Ldarg_1));
            il.Emit(OpCodes.Brfalse, end);
        }

        switch (kind)
        {
            case Kind.Array:
                // if (index == result.Length) Array.Resize(ref result, index * 2);
                Label room = il.DefineLabel();
                il.Emit(OpCodes.Ldloc, index);
                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ldlen);
                il.Emit(OpCodes.Conv_I4);
                il.Emit(OpCodes.Bne_Un, room);
                il.Emit(OpCodes.Ldloca, result);
                il.Emit(OpCodes.Ldloc, index);
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Shl);
                il.Emit(OpCodes.Call, typeof(Array).GetMethod(nameof(Array.Resize))!.MakeGenericMethod(element));
                il.MarkLabel(room);
                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ldloc, index);
                EmitElement(context, source, read, element);
                il.Emit(OpCodes.Stelem, element);
                break;

            case Kind.Dictionary:
                il.Emit(OpCodes.Ldloc, result);
                il.Emit(OpCodes.Ldloc, key!);
                EmitElement(context, source, read, element);
                il.Emit(OpCodes.Callvirt, result.LocalType.GetMethod("set_Item")!);
                break;

            case Kind.Set:
                il.Emit(OpCodes.Ldloc, result);
                EmitElement(context, source, read, element);
                il.Emit(OpCodes.Callvirt, result.LocalType.GetMethod("Add")!);
                il.Emit(OpCodes.Pop);
                break;

            default:
                il.Emit(OpCodes.Ldloc, result);
                EmitElement(context, source, read, element);
                il.Emit(OpCodes.Callvirt, result.LocalType.GetMethod("Add")!);
                break;
        }

        il.Emit(OpCodes.Ldloc, index);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Stloc, index);
        il.Emit(OpCodes.Br, loop);

        il.MarkLabel(end);
        il.BeginCatchBlock(typeof(Exception));
        il.Emit(OpCodes.Stloc, error);
        il.Emit(OpCodes.Ldloc, error);

        if (kind == Kind.Dictionary)
        {
            il.Emit(OpCodes.Ldloc, entered!);
            il.Emit(OpCodes.Ldloc, key!);
            ReaderMapSource.LoadType(il, element);
            il.Emit(OpCodes.Call, Entry);
        }
        else
        {
            il.Emit(OpCodes.Ldloc, index);
            ReaderMapSource.LoadType(il, element);
            il.Emit(OpCodes.Call, Element);
        }

        il.Emit(OpCodes.Stloc, thrown);
        il.Emit(OpCodes.Ldloc, thrown);
        il.Emit(OpCodes.Brtrue, throwIt);
        il.Emit(OpCodes.Rethrow);
        il.MarkLabel(throwIt);
        il.Emit(OpCodes.Ldloc, thrown);
        il.Emit(OpCodes.Throw);
        il.EndExceptionBlock();

        if (kind == Kind.Array)
        {
            // if (index != result.Length) Array.Resize(ref result, index);
            Label exact = il.DefineLabel();
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Ldloc, result);
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_I4);
            il.Emit(OpCodes.Beq, exact);
            il.Emit(OpCodes.Ldloca, result);
            il.Emit(OpCodes.Ldloc, index);
            il.Emit(OpCodes.Call, typeof(Array).GetMethod(nameof(Array.Resize))!.MakeGenericMethod(element));
            il.MarkLabel(exact);
        }

        il.Emit(OpCodes.Ldloc, result);
        il.Emit(OpCodes.Ret);

        return method.CreateDelegate(source.ReadType(target), context.Constants());
    }

    /// <summary>
    /// Pushes one element, or the value of one entry: <c>default</c> where the reader is on a null and the
    /// type has a null, else the read, which says what is wrong with a null that the type cannot hold.
    /// </summary>
    private static void EmitElement(EmitContext context, ReaderSource source, ReaderRead read, Type element)
    {
        ILGenerator il = context.IL;
        bool nullable = Nullable.GetUnderlyingType(element) != null;

        // What a method for an object or a collection reads tests for null as its first step.
        if (!nullable && (element.IsValueType || read.TestsNull))
        {
            read.Emit(context);
            return;
        }

        Label some = il.DefineLabel();
        Label done = il.DefineLabel();

        DelegateCall.Emit(context, source.NullCall, () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Brfalse, some);

        if (nullable)
        {
            LocalBuilder none = il.DeclareLocal(element);
            il.Emit(OpCodes.Ldloca, none);
            il.Emit(OpCodes.Initobj, element);
            il.Emit(OpCodes.Ldloc, none);
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
        }

        il.Emit(OpCodes.Br, done);
        il.MarkLabel(some);
        read.Emit(context);

        if (nullable)
        {
            il.Emit(OpCodes.Newobj, element.GetConstructor([read.Type])!);
        }

        il.MarkLabel(done);
    }
}
