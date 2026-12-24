using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>
/// Writes the completion of one class down as IL: for each field that can hold something that is
/// copied, the reference is read from the original, copied, and written to the copy; a struct with
/// references in it is completed where it lies, field by field, by its address.
/// </summary>
/// <remarks>
/// For an <c>Order</c> with a sealed <c>Address</c> and a <c>List&lt;Line&gt;</c> it reads, in C# terms:
/// <code>
/// if (original.address != null) copy.address = copier.CopyOf(original.address, addressPlan);
/// if (original.lines != null) copy.lines = copier.CopyAny(original.lines, linesSite);
/// </code>
/// A field of a sealed class has the plan of that class as a constant; any other reference is copied
/// through a <see cref="DeepSite"/>, which compares the class of the object with the ones it has met.
/// Where the shell of the declared class is emitted code, an object of exactly that class is looked up
/// and its shell made in the method itself (see <see cref="EmitReference"/>). A field that holds only
/// numbers, strings or other things passed on is not touched: the shell has it already. The method
/// writes read-only fields too, which a method made with <c>skipVisibility</c> may.
/// </remarks>
internal sealed class DeepEmitter
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly MethodInfo CopyOfMethod = typeof(DeepCopier).GetMethod(nameof(DeepCopier.CopyOf))!;
    private static readonly MethodInfo CopyAnyMethod = typeof(DeepCopier).GetMethod(nameof(DeepCopier.CopyAny))!;
    private static readonly MethodInfo UnfitMethod = typeof(DeepUse).GetMethod(nameof(DeepUse.Unfit))!;
    private static readonly MethodInfo EnterMethod = typeof(DeepCopier).GetMethod(nameof(DeepCopier.Enter))!;
    private static readonly MethodInfo EnterLeafMethod = typeof(DeepCopier).GetMethod(nameof(DeepCopier.EnterLeaf))!;
    private static readonly MethodInfo TypeOfMethod = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!;
    private static readonly MethodInfo GetTypeMethod = typeof(object).GetMethod(nameof(GetType))!;
    private static readonly MethodInfo TypeEqualsMethod = typeof(Type).GetMethod("op_Equality", [typeof(Type), typeof(Type)])!;
    private static readonly MethodInfo UninitializedMethod = typeof(System.Runtime.CompilerServices.RuntimeHelpers).GetMethod("GetUninitializedObject")!;
    private static readonly MethodInfo ArrayCopyMethod = typeof(Array).GetMethod(nameof(Array.Copy), [typeof(Array), typeof(Array), typeof(int)])!;

    private readonly ILGenerator _il;
    private readonly EmitContext _context;
    private readonly DeepRegistry _registry;
    private readonly short _copier;
    private readonly LocalBuilder[] _references;
    private readonly LocalBuilder[] _copies;
    private readonly LocalBuilder _place;

    /// <summary>0 in the completion of the method's own object; 1 in the completion of an object it reached, made in place.</summary>
    private int _depth;

    private DeepEmitter(ILGenerator il, DeepRegistry registry, short copier)
    {
        _il = il;
        _context = new EmitContext(il);
        _registry = registry;
        _copier = copier;
        _references = [il.DeclareLocal(typeof(object)), il.DeclareLocal(typeof(object))];
        _copies = [il.DeclareLocal(typeof(object)), il.DeclareLocal(typeof(object))];
        _place = il.DeclareLocal(typeof(object).MakeByRefType());
    }

    /// <summary>The completion of an object, an array or a box of a struct: <c>void Complete(object[] constants, object original, object copy, ref DeepCopier copier)</c>.</summary>
    public static DeepCompletion Complete(DeepRegistry registry, Type type)
    {
        DynamicMethod method = new($"DeepComplete{type.Name}", typeof(void),
            [typeof(object?[]), typeof(object), typeof(object), typeof(DeepCopier).MakeByRefType()], typeof(DeepEmitter).Module, skipVisibility: true);
        DeepEmitter emitter = new(method.GetILGenerator(), registry, copier: 3);
        ILGenerator il = emitter._il;

        if (type.IsArray)
        {
            emitter.EmitArray(type);
        }
        else if (type.IsValueType)
        {
            emitter.EmitValue(type, () =>
            {
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Unbox, type);
            });
        }
        else
        {
            emitter.EmitObject(DeepFields.Of(type), () => il.Emit(OpCodes.Ldarg_1), () => il.Emit(OpCodes.Ldarg_2));
        }

        il.Emit(OpCodes.Ret);
        return (DeepCompletion)method.CreateDelegate(typeof(DeepCompletion), emitter._context.Constants());
    }

    /// <summary>
    /// The method that makes the shell of an object: <c>object Shell(object[] constants, object original)</c>, a
    /// copy with the same fields but those that the completion writes, or null where <c>MemberwiseClone</c>
    /// makes it (see <see cref="MakesShell"/>).
    /// </summary>
    public static Func<object, object>? Shell(DeepRegistry registry, Type type)
    {
        if (!MakesShell(type))
        {
            return null;
        }

        DynamicMethod method = new($"DeepShell{type.Name}", typeof(object),
            [typeof(object?[]), typeof(object)], typeof(DeepEmitter).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        EmitContext context = new(il);
        LocalBuilder copy = il.DeclareLocal(typeof(object));
        EmitShell(il, registry, type, () => il.Emit(OpCodes.Ldarg_1), copy);
        il.Emit(OpCodes.Ldloc, copy);
        il.Emit(OpCodes.Ret);
        return (Func<object, object>)method.CreateDelegate(typeof(Func<object, object>), context.Constants());
    }

    /// <summary>
    /// Whether a shell of <paramref name="type"/> is made by emitted code: a one-dimensional array is a new array;
    /// an object or a box is allocated without a constructor and its fields are copied one by one, on .NET 10,
    /// where that allocation is quick. Elsewhere <c>MemberwiseClone</c> makes it.
    /// </summary>
    public static bool MakesShell(Type type)
    {
        bool vector = type.IsArray && type == type.GetElementType()!.MakeArrayType();
#if NET10_0_OR_GREATER
        return vector || !type.IsArray;
#else
        return vector;
#endif
    }

    /// <summary>
    /// Makes the shell of an object of exactly <paramref name="type"/>, which <paramref name="original"/> pushes, into
    /// <paramref name="copy"/>: every field or element is copied but the references that the completion follows,
    /// which it reads from the original and writes itself. A box of a struct is copied whole, and completed in place.
    /// </summary>
    private static void EmitShell(ILGenerator il, DeepRegistry registry, Type type, Action original, LocalBuilder copy)
    {
        if (type.IsArray)
        {
            // copy = new E[original.Length]; and, unless the completion writes each element, Array.Copy(original, copy, original.Length);
            Type element = type.GetElementType()!;
            LocalBuilder length = il.DeclareLocal(typeof(int));
            original();
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_I4);
            il.Emit(OpCodes.Stloc, length);
            il.Emit(OpCodes.Ldloc, length);
            il.Emit(OpCodes.Newarr, element);
            il.Emit(OpCodes.Stloc, copy);

            if (!Followed(registry, element))
            {
                original();
                il.Emit(OpCodes.Ldloc, copy);
                il.Emit(OpCodes.Ldloc, length);
                il.Emit(OpCodes.Call, ArrayCopyMethod);
            }

            return;
        }

        il.Emit(OpCodes.Ldtoken, type);
        il.Emit(OpCodes.Call, TypeOfMethod);
        il.Emit(OpCodes.Call, UninitializedMethod);
        il.Emit(OpCodes.Stloc, copy);

        if (type.IsValueType)
        {
            // *(T*)copy = *(T*)original, by the boxes' addresses.
            il.Emit(OpCodes.Ldloc, copy);
            il.Emit(OpCodes.Unbox, type);
            original();
            il.Emit(OpCodes.Unbox, type);
            il.Emit(OpCodes.Ldobj, type);
            il.Emit(OpCodes.Stobj, type);
            return;
        }

        foreach (FieldInfo field in DeepFields.Of(type))
        {
            if (!Followed(registry, field.FieldType))
            {
                il.Emit(OpCodes.Ldloc, copy);
                original();
                il.Emit(OpCodes.Ldfld, field);
                il.Emit(OpCodes.Stfld, field);
            }
        }
    }

    /// <summary>
    /// Whether a field or element of a declared type is a reference that the completion follows, reading it from
    /// the original and writing its copy, so that a shell made by emitted code leaves it out.
    /// </summary>
    private static bool Followed(DeepRegistry registry, Type declared)
        => !declared.IsValueType && registry.SlotNeedsWork(declared);

    /// <summary>The completion of a struct by reference: <c>void Complete(object[] constants, ref T value, ref DeepCopier copier)</c>.</summary>
    public static DeepStructCompletion<T> CompleteStruct<T>(DeepRegistry registry)
    {
        DynamicMethod method = new($"DeepComplete{typeof(T).Name}", typeof(void),
            [typeof(object?[]), typeof(T).MakeByRefType(), typeof(DeepCopier).MakeByRefType()], typeof(DeepEmitter).Module, skipVisibility: true);
        DeepEmitter emitter = new(method.GetILGenerator(), registry, copier: 2);
        ILGenerator il = emitter._il;
        emitter.EmitValue(typeof(T), () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Ret);
        return (DeepStructCompletion<T>)method.CreateDelegate(typeof(DeepStructCompletion<T>), emitter._context.Constants());
    }

    /// <summary>
    /// Completes the fields of an object, which <paramref name="copy"/> pushes: a reference that is followed is read from
    /// the original, which <paramref name="original"/> pushes, as the shell does not copy it, and its copy stored in the
    /// field; a struct is completed in place.
    /// </summary>
    private void EmitObject(List<FieldInfo> fields, Action original, Action copy)
    {
        DeepFields.CheckLayout(fields, _registry.SlotNeedsWork);

        foreach (FieldInfo field in fields)
        {
            if (!Followed(_registry, field.FieldType))
            {
                EmitSlot(field.FieldType, () =>
                {
                    copy();
                    _il.Emit(OpCodes.Ldflda, field);
                });

                continue;
            }

            EmitReference(field.FieldType,
                load: () =>
                {
                    original();
                    _il.Emit(OpCodes.Ldfld, field);
                },
                beginStore: copy,
                endStore: () => _il.Emit(OpCodes.Stfld, field));
        }
    }

    /// <summary>Completes the fields of a struct where it lies; <paramref name="address"/> pushes the address of a field.</summary>
    private void EmitFields(List<FieldInfo> fields, Action<FieldInfo> address)
    {
        DeepFields.CheckLayout(fields, _registry.SlotNeedsWork);

        foreach (FieldInfo field in fields)
        {
            EmitSlot(field.FieldType, () => address(field));
        }
    }

    /// <summary>Completes one slot of a declared type, whose address <paramref name="address"/> pushes, if it has anything to do.</summary>
    private void EmitSlot(Type declared, Action address)
    {
        if (!_registry.SlotNeedsWork(declared))
        {
            return;
        }

        if (declared.IsValueType)
        {
            EmitValue(declared, address);
            return;
        }

        EmitReference(declared,
            load: () =>
            {
                address();
                _il.Emit(OpCodes.Ldind_Ref);
            },
            beginStore: address,
            endStore: () => _il.Emit(OpCodes.Stind_Ref));
    }

    /// <summary>
    /// Copies a reference in a slot: <c>if (value != null) slot = copier.CopyOf(value, plan)</c>, or
    /// <c>CopyAny(value, site)</c> where the slot can hold more than one class. Where the declared class is one
    /// whose shell is made by emitted code, an object of exactly that class is looked up and, if it is new, its
    /// shell is made right here: <c>ref place = ref copier.Enter(value, plan); place ??= shell</c>. In the
    /// completion of the method's own object, such a shell is completed right here too, and entered with no plan:
    /// what it refers to gets shells, which are completed later, so that this goes one level deep and no further.
    /// An element of an array (<paramref name="item"/>) whose shell is complete as it is made is entered by
    /// <c>EnterLeaf</c>, which the JIT compiles into the loop.
    /// </summary>
    private void EmitReference(Type declared, Action load, Action beginStore, Action endStore, bool item = false)
    {
        LocalBuilder reference = _references[_depth];
        LocalBuilder copy = _copies[_depth];
        Label done = _il.DefineLabel();
        Label store = _il.DefineLabel();
        load();
        _il.Emit(OpCodes.Stloc, reference);
        _il.Emit(OpCodes.Ldloc, reference);
        _il.Emit(OpCodes.Brfalse, done);

        bool exact = declared.IsSealed && !declared.IsArray;
        DeepClonePlan? inline = InlinePlan(declared);

        if (inline != null)
        {
            Label other = _il.DefineLabel();

            if (!exact)
            {
                // if (value.GetType() == typeof(declared))
                _il.Emit(OpCodes.Ldloc, reference);
                _il.Emit(OpCodes.Callvirt, GetTypeMethod);
                _il.Emit(OpCodes.Ldtoken, declared);
                _il.Emit(OpCodes.Call, TypeOfMethod);
                _il.Emit(OpCodes.Call, TypeEqualsMethod);
                _il.Emit(OpCodes.Brfalse, other);
            }

            bool inPlace = _depth == 0 && inline.Completion != null;
            _il.Emit(OpCodes.Ldarg, _copier);
            _il.Emit(OpCodes.Ldloc, reference);

            if (item && inline.Completion == null)
            {
                _il.Emit(OpCodes.Call, EnterLeafMethod);
            }
            else
            {
                if (inPlace || inline.Completion == null)
                {
                    _il.Emit(OpCodes.Ldnull);
                }
                else
                {
                    EmitConstant(inline);
                }

                _il.Emit(OpCodes.Call, EnterMethod);
            }

            _il.Emit(OpCodes.Stloc, _place);
            _il.Emit(OpCodes.Ldloc, _place);
            _il.Emit(OpCodes.Ldind_Ref);
            _il.Emit(OpCodes.Stloc, copy);
            _il.Emit(OpCodes.Ldloc, copy);
            _il.Emit(OpCodes.Brtrue, store);
            EmitShell(_il, _registry, declared, () => _il.Emit(OpCodes.Ldloc, reference), copy);
            _il.Emit(OpCodes.Ldloc, _place);
            _il.Emit(OpCodes.Ldloc, copy);
            _il.Emit(OpCodes.Stind_Ref);

            if (inPlace)
            {
                // Entered first, so that a reference back to it finds it.
                _depth++;
                EmitCompletion(declared, () => _il.Emit(OpCodes.Ldloc, reference), () => _il.Emit(OpCodes.Ldloc, copy));
                _depth--;
            }

            _il.Emit(OpCodes.Br, store);
            _il.MarkLabel(other);
        }

        if (inline == null || !exact)
        {
            _il.Emit(OpCodes.Ldarg, _copier);
            _il.Emit(OpCodes.Ldloc, reference);

            if (exact)
            {
                EmitConstant(_registry.PlanFor(declared));
                _il.Emit(OpCodes.Call, CopyOfMethod);
            }
            else
            {
                EmitConstant(new DeepSite());
                _il.Emit(OpCodes.Call, CopyAnyMethod);
            }

            _il.Emit(OpCodes.Stloc, copy);

            if (_registry.Uses && declared != typeof(object))
            {
                // A function's copy can be of another class: if (copy is not declared) throw DeepUse.Unfit(copy, value, typeof(declared)).
                _il.Emit(OpCodes.Ldloc, copy);
                _il.Emit(OpCodes.Isinst, declared);
                _il.Emit(OpCodes.Brtrue, store);
                _il.Emit(OpCodes.Ldloc, copy);
                _il.Emit(OpCodes.Ldloc, reference);
                _il.Emit(OpCodes.Ldtoken, declared);
                _il.Emit(OpCodes.Call, TypeOfMethod);
                _il.Emit(OpCodes.Call, UnfitMethod);
                _il.Emit(OpCodes.Throw);
            }
        }

        _il.MarkLabel(store);
        beginStore();
        _il.Emit(OpCodes.Ldloc, copy);
        endStore();
        _il.MarkLabel(done);
    }

    /// <summary>
    /// The plan of a declared class whose objects of exactly that class are copied by a shell made in place:
    /// a class or a one-dimensional array that is copied field by field, whose shell is emitted code.
    /// Null for an interface, an abstract class, <see cref="object"/>, or a class that is passed on, copied
    /// by a function, or built anew.
    /// </summary>
    private DeepClonePlan? InlinePlan(Type declared)
        => !declared.IsInterface && !declared.IsAbstract && declared != typeof(object) && MakesShell(declared)
            && _registry.PlanFor(declared) is DeepClonePlan { Proxies: false } plan
            ? plan
            : null;

    /// <summary>Completes an object or a one-dimensional array of exactly <paramref name="type"/> whose shell was made by emitted code.</summary>
    private void EmitCompletion(Type type, Action original, Action copy)
    {
        if (type.IsArray)
        {
            EmitVector(type, original, copy);
        }
        else
        {
            EmitObject(DeepFields.Of(type), original, copy);
        }
    }

    /// <summary>Completes a struct that has something to do, where it lies; <paramref name="address"/> pushes its address.</summary>
    private void EmitValue(Type value, Action address)
    {
        if (_registry.StructUse(value) is { } use)
        {
            EmitConstant(use);
            address();
            _il.Emit(OpCodes.Call, use.GetType().GetMethod(nameof(DeepUse<int>.Replace))!);
            return;
        }

        LocalBuilder at = _il.DeclareLocal(value.MakeByRefType());
        address();
        _il.Emit(OpCodes.Stloc, at);

        if (Nullable.GetUnderlyingType(value) is { } inner
            && value.GetField("hasValue", Hidden) is { } hasValue
            && value.GetField("value", Hidden) is { } held)
        {
            // A nullable with no value has a default inside, which is not completed (nor put through a function).
            Label done = _il.DefineLabel();
            _il.Emit(OpCodes.Ldloc, at);
            _il.Emit(OpCodes.Ldfld, hasValue);
            _il.Emit(OpCodes.Brfalse, done);
            EmitValue(inner, () =>
            {
                _il.Emit(OpCodes.Ldloc, at);
                _il.Emit(OpCodes.Ldflda, held);
            });
            _il.MarkLabel(done);
            return;
        }

        List<FieldInfo> fields = DeepFields.Of(value);
        int length = DeepFields.InlineLength(value);

        if (length > 0 && fields.Count == 1)
        {
            EmitInline(at, fields[0], length);
            return;
        }

        EmitFields(fields, field =>
        {
            _il.Emit(OpCodes.Ldloc, at);
            _il.Emit(OpCodes.Ldflda, field);
        });
    }

    /// <summary>Completes each element of an inline array: the field is the first, and the others follow it in memory.</summary>
    private void EmitInline(LocalBuilder at, FieldInfo element, int length)
    {
        LocalBuilder index = _il.DeclareLocal(typeof(int));
        Label check = _il.DefineLabel();
        Label body = _il.DefineLabel();
        _il.Emit(OpCodes.Ldc_I4_0);
        _il.Emit(OpCodes.Stloc, index);
        _il.Emit(OpCodes.Br, check);
        _il.MarkLabel(body);
        EmitSlot(element.FieldType, () =>
        {
            _il.Emit(OpCodes.Ldloc, at);
            _il.Emit(OpCodes.Ldflda, element);
            _il.Emit(OpCodes.Ldloc, index);
            _il.Emit(OpCodes.Conv_I);
            _il.Emit(OpCodes.Sizeof, element.FieldType);
            _il.Emit(OpCodes.Mul);
            _il.Emit(OpCodes.Add);
        });
        _il.Emit(OpCodes.Ldloc, index);
        _il.Emit(OpCodes.Ldc_I4_1);
        _il.Emit(OpCodes.Add);
        _il.Emit(OpCodes.Stloc, index);
        _il.MarkLabel(check);
        _il.Emit(OpCodes.Ldloc, index);
        _il.Emit(OpCodes.Ldc_I4, length);
        _il.Emit(OpCodes.Blt, body);
    }

    /// <summary>Completes each element of an array (argument 2), of any rank and bounds.</summary>
    private void EmitArray(Type type)
    {
        Type element = type.GetElementType()!;

        if (type == element.MakeArrayType())
        {
            EmitVector(type, () => _il.Emit(OpCodes.Ldarg_1), () => _il.Emit(OpCodes.Ldarg_2));
            return;
        }

        LocalBuilder array = _il.DeclareLocal(type);
        _il.Emit(OpCodes.Ldarg_2);
        _il.Emit(OpCodes.Stloc, array);

        // An empty array has nothing to complete, and the last index of an empty dimension can lie below its first.
        Label empty = _il.DefineLabel();
        _il.Emit(OpCodes.Ldloc, array);
        _il.Emit(OpCodes.Callvirt, typeof(Array).GetProperty(nameof(Array.Length))!.GetMethod!);
        _il.Emit(OpCodes.Brfalse, empty);

        int rank = type.GetArrayRank();
        LocalBuilder[] indexes = new LocalBuilder[rank];
        LocalBuilder[] firsts = new LocalBuilder[rank];
        LocalBuilder[] lasts = new LocalBuilder[rank];
        MethodInfo address = type.GetMethod("Address")!;

        for (int dimension = 0; dimension < rank; dimension++)
        {
            indexes[dimension] = _il.DeclareLocal(typeof(int));
            firsts[dimension] = _il.DeclareLocal(typeof(int));
            lasts[dimension] = _il.DeclareLocal(typeof(int));
            _il.Emit(OpCodes.Ldloc, array);
            _il.Emit(OpCodes.Ldc_I4, dimension);
            _il.Emit(OpCodes.Callvirt, typeof(Array).GetMethod(nameof(Array.GetLowerBound))!);
            _il.Emit(OpCodes.Stloc, firsts[dimension]);
            _il.Emit(OpCodes.Ldloc, array);
            _il.Emit(OpCodes.Ldc_I4, dimension);
            _il.Emit(OpCodes.Callvirt, typeof(Array).GetMethod(nameof(Array.GetUpperBound))!);
            _il.Emit(OpCodes.Stloc, lasts[dimension]);
        }

        EmitDimension(0);
        _il.MarkLabel(empty);

        void EmitDimension(int dimension)
        {
            // for (index = first; index <= last; index++), ending at the last index before it is counted on, so that a last of int.MaxValue ends.
            Label check = _il.DefineLabel();
            Label body = _il.DefineLabel();
            Label end = _il.DefineLabel();
            _il.Emit(OpCodes.Ldloc, firsts[dimension]);
            _il.Emit(OpCodes.Stloc, indexes[dimension]);
            _il.Emit(OpCodes.Br, check);
            _il.MarkLabel(body);

            if (dimension + 1 < rank)
            {
                EmitDimension(dimension + 1);
            }
            else
            {
                EmitSlot(element, () =>
                {
                    _il.Emit(OpCodes.Ldloc, array);

                    foreach (LocalBuilder index in indexes)
                    {
                        _il.Emit(OpCodes.Ldloc, index);
                    }

                    _il.Emit(OpCodes.Call, address);
                });
            }

            _il.Emit(OpCodes.Ldloc, indexes[dimension]);
            _il.Emit(OpCodes.Ldloc, lasts[dimension]);
            _il.Emit(OpCodes.Beq, end);
            _il.Emit(OpCodes.Ldloc, indexes[dimension]);
            _il.Emit(OpCodes.Ldc_I4_1);
            _il.Emit(OpCodes.Add);
            _il.Emit(OpCodes.Stloc, indexes[dimension]);
            _il.Emit(OpCodes.Br, body);
            _il.MarkLabel(check);
            _il.Emit(OpCodes.Ldloc, indexes[dimension]);
            _il.Emit(OpCodes.Ldloc, lasts[dimension]);
            _il.Emit(OpCodes.Ble, body);
            _il.MarkLabel(end);
        }
    }

    /// <summary>Completes each element of a one-dimensional array with a lower bound of zero.</summary>
    private void EmitVector(Type type, Action original, Action copy)
    {
        Type element = type.GetElementType()!;
        LocalBuilder array = _il.DeclareLocal(type);
        LocalBuilder source = _il.DeclareLocal(type);
        copy();
        _il.Emit(OpCodes.Stloc, array);
        original();
        _il.Emit(OpCodes.Stloc, source);
        LocalBuilder index = _il.DeclareLocal(typeof(int));
        LocalBuilder length = _il.DeclareLocal(typeof(int));
        Label check = _il.DefineLabel();
        Label body = _il.DefineLabel();
        _il.Emit(OpCodes.Ldloc, array);
        _il.Emit(OpCodes.Ldlen);
        _il.Emit(OpCodes.Conv_I4);
        _il.Emit(OpCodes.Stloc, length);
        _il.Emit(OpCodes.Ldc_I4_0);
        _il.Emit(OpCodes.Stloc, index);
        _il.Emit(OpCodes.Br, check);
        _il.MarkLabel(body);

        if (element.IsValueType)
        {
            EmitSlot(element, () =>
            {
                _il.Emit(OpCodes.Ldloc, array);
                _il.Emit(OpCodes.Ldloc, index);
                _il.Emit(OpCodes.Ldelema, element);
            });
        }
        else
        {
            // The shell is a new array (see EmitShell): each element is read from the original, and its copy written by
            // an address taken without the check of the array's class (the readonly prefix), which a covariant store would
            // make: the copy is an array of exactly its element type.
            EmitReference(element,
                load: () =>
                {
                    _il.Emit(OpCodes.Ldloc, source);
                    _il.Emit(OpCodes.Ldloc, index);
                    _il.Emit(OpCodes.Ldelem_Ref);
                },
                beginStore: () =>
                {
                    _il.Emit(OpCodes.Ldloc, array);
                    _il.Emit(OpCodes.Ldloc, index);
                    _il.Emit(OpCodes.Readonly);
                    _il.Emit(OpCodes.Ldelema, element);
                },
                endStore: () => _il.Emit(OpCodes.Stind_Ref),
                item: true);
        }

        _il.Emit(OpCodes.Ldloc, index);
        _il.Emit(OpCodes.Ldc_I4_1);
        _il.Emit(OpCodes.Add);
        _il.Emit(OpCodes.Stloc, index);
        _il.MarkLabel(check);
        _il.Emit(OpCodes.Ldloc, index);
        _il.Emit(OpCodes.Ldloc, length);
        _il.Emit(OpCodes.Blt, body);
    }

    /// <summary>Pushes an object that exists when the method is made as one of the method's constants, with no cast: the method knows its class.</summary>
    private void EmitConstant(object value)
    {
        _il.Emit(OpCodes.Ldarg_0);
        _il.Emit(OpCodes.Ldc_I4, _context.Reserve(value));
        _il.Emit(OpCodes.Ldelem_Ref);
    }
}
