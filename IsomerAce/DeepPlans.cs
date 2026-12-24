using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Text;

namespace IsomerAce;

/// <summary>What a compiled completion does: the fields of a copy that refer to originals are made to refer to their copies.</summary>
/// <param name="original">The object copied.</param>
/// <param name="copy">Its copy, made by the plan's shell.</param>
/// <param name="copier">The copy in progress.</param>
internal delegate void DeepCompletion(object original, object copy, ref DeepCopier copier);

/// <summary>Completes a struct where it lies: its fields that refer to originals are made to refer to their copies.</summary>
internal delegate void DeepStructCompletion<T>(ref T value, ref DeepCopier copier);

/// <summary>
/// How the objects of one class are copied: whether they are passed on, how the copy is made
/// before its fields are followed (the shell), and the method that follows them (the completion).
/// </summary>
/// <param name="type">The class at run time.</param>
/// <param name="passes">Whether objects of the class are passed on as they are.</param>
/// <param name="shellFirst">Whether the shell is made before its object is entered.</param>
internal abstract class DeepPlan(Type type, bool passes, bool shellFirst = false)
{
    /// <summary>The class at run time.</summary>
    public Type Type => type;

    /// <summary>Whether objects of the class are passed on as they are; the shell and completion are then never used.</summary>
    public bool Passes => passes;

    /// <summary>
    /// Whether the shell is made before its object is entered: where making it can enter other objects (a
    /// dictionary's comparer) or can give the original itself (a transparent proxy).
    /// </summary>
    public bool ShellFirst => shellFirst;

    /// <summary>What completes a shell, or null when a shell is complete as it is made.</summary>
    public DeepCompletion? Completion;

    /// <summary>
    /// The copy of <paramref name="original"/> before its references are followed; the original itself
    /// where it is passed on after all (a transparent proxy). It may copy other objects first, as a
    /// dictionary copies its comparer.
    /// </summary>
    public abstract object Shell(object original, ref DeepCopier copier);
}

/// <summary>A class whose objects are passed on as they are.</summary>
internal sealed class DeepPassedPlan(Type type) : DeepPlan(type, passes: true)
{
    public override object Shell(object original, ref DeepCopier copier) => original;
}

/// <summary>
/// A class whose objects are copied as they are, field by field, and completed by a method compiled for
/// the class: an object, an array, or a box of a struct with references in it. The shell is made by a
/// method compiled for the class where the runtime allocates an object without a constructor quickly,
/// and by <c>MemberwiseClone</c> elsewhere.
/// </summary>
internal sealed class DeepClonePlan : DeepPlan
{
    /// <summary>The runtime's <c>MemberwiseClone</c>, which is protected, called from a method that may call it.</summary>
    private static readonly Func<object, object> Clone = MakeClone();

    /// <summary>On .NET Framework, whether an object is a transparent proxy; null on other runtimes.</summary>
    private static readonly Func<object, bool>? IsProxy = FindIsProxy();

    private readonly DeepRegistry _registry;
    private DeepCompletion? _compiled;
    private Func<object, object>? _shell;

    public DeepClonePlan(DeepRegistry registry, Type type, bool work)
        : base(type, passes: false, shellFirst: CanBeProxy(type))
    {
        _registry = registry;

        if (work)
        {
            Completion = CompileAndComplete;
        }
    }

    /// <summary>Whether an object of the class can be a transparent proxy, which is passed on as it is.</summary>
    public bool Proxies => ShellFirst;

    public override object Shell(object original, ref DeepCopier copier)
        => Proxies && IsProxy!(original) ? original : (_shell ?? CompileShell())(original);

    /// <summary>The shell's method, compiled on first use.</summary>
    private Func<object, object> CompileShell()
    {
        lock (_registry.Gate)
        {
            return _shell ??= DeepEmitter.Shell(_registry, Type) ?? Clone;
        }
    }

    /// <summary>The completion until it is compiled: compiles it, keeps it, and runs it.</summary>
    private void CompileAndComplete(object original, object copy, ref DeepCopier copier)
    {
        DeepCompletion compiled;

        lock (_registry.Gate)
        {
            compiled = _compiled ??= DeepEmitter.Complete(_registry, Type);
            Volatile.Write(ref Completion, compiled);
        }

        compiled(original, copy, ref copier);
    }

    private static bool CanBeProxy(Type type) => IsProxy != null && typeof(MarshalByRefObject).IsAssignableFrom(type);

    private static Func<object, object> MakeClone()
    {
        DynamicMethod method = new("DeepClone", typeof(object), [typeof(object)], typeof(DeepClonePlan).Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Func<object, object>>();
    }

    /// <summary>
    /// <c>RemotingServices.IsTransparentProxy</c>, found by name: only .NET Framework has it, and a
    /// proxy stands for an object elsewhere, which a copy of its fields would not.
    /// </summary>
    private static Func<object, bool>? FindIsProxy()
        => Type.GetType("System.Runtime.Remoting.RemotingServices, mscorlib", throwOnError: false)
            ?.GetMethod("IsTransparentProxy", BindingFlags.Public | BindingFlags.Static, null, [typeof(object)], null) is { } method
            && method.ReturnType == typeof(bool)
            ? (Func<object, bool>)method.CreateDelegate(typeof(Func<object, bool>))
            : null;
}

/// <summary>A class whose objects are copied by a function registered with <see cref="Mapper.CopyWith{T}"/>.</summary>
internal sealed class DeepUsePlan(Type type, DeepUse use) : DeepPlan(type, passes: false)
{
    public override object Shell(object original, ref DeepCopier copier) => use.Copy(original);
}

/// <summary>A function registered with <see cref="Mapper.CopyWith{T}"/>.</summary>
internal abstract class DeepUse
{
    /// <summary>The copy of an object (or of a boxed struct), checked.</summary>
    public abstract object Copy(object original);

    /// <summary>
    /// The error for a copy that a function gave of a class that the place of the original cannot hold:
    /// a field, an element or a value declared as <paramref name="declared"/>.
    /// </summary>
    public static InvalidOperationException Unfit(object copy, object original, Type declared)
        => new($"The copy that a Mapper.CopyWith function gave for a {Routes.Name(original.GetType())} is a {Routes.Name(copy.GetType())}, which cannot be put where the {Routes.Name(original.GetType())} is: that place is declared as {Routes.Name(declared)}.");
}

/// <summary>
/// A function registered with <see cref="Mapper.CopyWith{T}"/> for <typeparamref name="T"/>. Its copy may be of
/// another class than the original; each place it is put checks that it can hold it.
/// </summary>
internal sealed class DeepUse<T>(Func<T, T> copy) : DeepUse
{
    public override object Copy(object original)
    {
        object? made = copy((T)original);

        if (made is null)
        {
            throw new InvalidOperationException(
                $"The copy that Mapper.CopyWith<{Routes.Name(typeof(T))}> gave for a {Routes.Name(original.GetType())} is null.");
        }

        return made;
    }

    /// <summary>Puts a struct through the function where it lies.</summary>
    public void Replace(ref T value) => value = copy(value);
}

/// <summary>A registration: a function, or none for an object passed on, and when it was made.</summary>
internal sealed record DeepRegistration(DeepUse? Use, long Order);

/// <summary>
/// The registrations in force and the plans made under them. A registration makes a new
/// registry, so a plan never outlives the registrations it was made by, and a copy that has
/// started keeps the registry it started with.
/// </summary>
internal sealed class DeepRegistry
{
    private static readonly Lock RegistrationGate = new();

    /// <summary>
    /// Classes passed on as they are, with what derives from them. Each is here because a copy of its
    /// fields would not be a copy of the thing; the reason is beside it.
    /// </summary>
    private static readonly Type[] PassedKinds =
    [
        // Code, not data: the copy of an object with an event has the handlers of the original.
        typeof(Delegate),

        // Reflection objects stand for code and metadata, of which there is one.
        typeof(MemberInfo),
        typeof(Assembly),
        typeof(Module),
        typeof(ParameterInfo),

        // A task is work under way, which the runtime and its awaiters know by reference.
        typeof(Task),

        // Its tokens are known to their callbacks by reference; a copy would cancel nothing.
        typeof(CancellationTokenSource),

        // Shared settings, read-only once in use, compared by reference in places.
        typeof(CultureInfo),
        typeof(Encoding),
        typeof(StringComparer),

        // One instance, compared by reference.
        typeof(DBNull),
        typeof(Missing),

        // The domain of the runtime the code runs in, of which there is one.
        typeof(AppDomain),

        // A scheduled callback: its state lies in the runtime's timer queue.
        typeof(System.Threading.Timer),
#if NET9_0_OR_GREATER

        // A lock held while it is copied would be held for ever by the copy.
        typeof(Lock),
#endif
    ];

    /// <summary>
    /// Generic classes passed on as they are, with what derives from them: the runtime's default
    /// comparers are compared by reference inside collections, an <see cref="AsyncLocal{T}"/> is the key of
    /// its value in the execution context, and a <see cref="System.Runtime.CompilerServices.ConditionalWeakTable{TKey, TValue}"/>
    /// keeps its entries in a container that the runtime knows by reference.
    /// </summary>
    private static readonly Type[] PassedDefinitions =
    [
        typeof(EqualityComparer<>),
        typeof(Comparer<>),
        typeof(AsyncLocal<>),
        typeof(System.Runtime.CompilerServices.ConditionalWeakTable<,>),
    ];

    private static long _order;
    private static volatile DeepRegistry _current = new([]);

    private readonly Dictionary<Type, DeepRegistration> _registered;
    private readonly bool _uses;
    private readonly ConcurrentDictionary<Type, DeepPlan> _plans = new();
    private readonly ConcurrentDictionary<Type, bool> _work = new();
    private readonly ConcurrentDictionary<Type, bool> _passes = new();

    private DeepRegistry(Dictionary<Type, DeepRegistration> registered)
    {
        _registered = registered;
        _uses = registered.Values.Any(registration => registration.Use != null);
    }

    /// <summary>The registry in force.</summary>
    public static DeepRegistry Current => _current;

    /// <summary>Whether a function is registered, so that a copy can be of another class than its original.</summary>
    public bool Uses => _uses;

    /// <summary>The plans of the classes copied at the root, so that a call compares the class of its value and does not look it up.</summary>
    public DeepSite Roots { get; } = new();

    /// <summary>Taken while a plan is made or compiled; a plan is found without it.</summary>
    public Lock Gate { get; } = new();

    /// <summary>Registers a type: passed on (no function) or copied by a function. Plans made before are dropped.</summary>
    public static void Register(Type type, DeepUse? use)
    {
        lock (RegistrationGate)
        {
            Dictionary<Type, DeepRegistration> registered = new(_current._registered)
            {
                [type] = new DeepRegistration(use, ++_order),
            };

            _current = new DeepRegistry(registered);
        }
    }

    /// <summary>The plan for objects whose class at run time is <paramref name="type"/>, made if it is not yet.</summary>
    public DeepPlan PlanFor(Type type)
    {
        if (_plans.TryGetValue(type, out DeepPlan? plan))
        {
            return plan;
        }

        lock (Gate)
        {
            if (!_plans.TryGetValue(type, out plan))
            {
                plan = Make(type);
                _plans[type] = plan;
            }

            return plan;
        }
    }

    /// <summary>
    /// Whether every object a slot of the declared reference type <paramref name="declared"/> can hold is
    /// passed on, so that the slot is left as it is.
    /// </summary>
    public bool AllPass(Type declared)
    {
        if (declared.IsArray)
        {
            return false;
        }

        if (declared.IsSealed)
        {
            return Passes(declared);
        }

        // A function registered for a class below the declared one would be missed; then the class is asked at run time.
        if (_uses)
        {
            return false;
        }

        return Registration(declared) != null || (!declared.IsInterface && BuiltInPass(declared));
    }

    /// <summary>
    /// Whether a struct has something to complete where it lies: a reference that is copied, or a
    /// function registered for it. A struct with only values and strings is complete as it is copied.
    /// </summary>
    public bool NeedsWork(Type value)
    {
        if (_work.TryGetValue(value, out bool work))
        {
            return work;
        }

        if (_registered.TryGetValue(value, out DeepRegistration? registration))
        {
            work = registration.Use != null;
        }
        else if (Nullable.GetUnderlyingType(value) is { } inner)
        {
            work = NeedsWork(inner);
        }
        else
        {
            work = DeepFields.Of(value).Any(field => SlotNeedsWork(field.FieldType));
        }

        _work[value] = work;
        return work;
    }

    /// <summary>Whether a slot (a field, an element) of a declared type has something to do.</summary>
    public bool SlotNeedsWork(Type declared)
    {
        if (DeepFields.IsNumber(declared))
        {
            return false;
        }

        return declared.IsValueType ? NeedsWork(declared) : !AllPass(declared);
    }

    /// <summary>The function registered for a struct itself, or null; <c>Share</c> gives null too.</summary>
    public DeepUse? StructUse(Type value)
        => _registered.TryGetValue(value, out DeepRegistration? registration) ? registration.Use : null;

    /// <summary>Whether objects whose class at run time is <paramref name="type"/> are passed on as they are; decided without making a plan.</summary>
    public bool Passes(Type type)
    {
        if (_passes.TryGetValue(type, out bool passes))
        {
            return passes;
        }

        if (Registration(type) is { } registration)
        {
            passes = registration.Use == null;
        }
        else if (type.IsValueType)
        {
            passes = !DeepFields.HasReferences(type);
        }
        else
        {
            passes = !type.IsArray && BuiltInPass(type);
        }

        _passes[type] = passes;
        return passes;
    }

    private DeepPlan Make(Type type)
    {
        if (Registration(type) is { } registration)
        {
            return registration.Use == null ? new DeepPassedPlan(type) : new DeepUsePlan(type, registration.Use);
        }

        if (type.IsValueType)
        {
            // A box of a value with no reference in it is passed on; any other box is copied, and completed where there is something to do.
            return DeepFields.HasReferences(type) ? new DeepClonePlan(this, type, NeedsWork(type)) : new DeepPassedPlan(type);
        }

        if (type.IsArray)
        {
            return new DeepClonePlan(this, type, SlotNeedsWork(type.GetElementType()!));
        }

        if (BuiltInPass(type))
        {
            return new DeepPassedPlan(type);
        }

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();

            if (definition == typeof(Dictionary<,>))
            {
                return (DeepPlan)Activator.CreateInstance(
                    typeof(DeepDictionaryPlan<,>).MakeGenericType(type.GenericTypeArguments), this)!;
            }

            if (definition == typeof(HashSet<>))
            {
                return (DeepPlan)Activator.CreateInstance(typeof(DeepSetPlan<>).MakeGenericType(type.GenericTypeArguments), this)!;
            }
        }

        bool work = DeepFields.Of(type).Any(field => SlotNeedsWork(field.FieldType));
        return new DeepClonePlan(this, type, work);
    }

    /// <summary>
    /// The registration that holds for an object of <paramref name="type"/>: the one for its class or the
    /// nearest base class, else the latest of those it can be assigned to (an interface, for example).
    /// </summary>
    private DeepRegistration? Registration(Type type)
    {
        if (_registered.Count == 0)
        {
            return null;
        }

        for (Type? current = type; current != null; current = current.BaseType)
        {
            if (_registered.TryGetValue(current, out DeepRegistration? registration))
            {
                return registration;
            }
        }

        DeepRegistration? latest = null;

        foreach ((Type registered, DeepRegistration registration) in _registered)
        {
            if (registered.IsAssignableFrom(type) && (latest == null || registration.Order > latest.Order))
            {
                latest = registration;
            }
        }

        return latest;
    }

    /// <summary>Whether objects of a class are passed on by the built-in rules; each holds for the classes derived from it too.</summary>
    private static bool BuiltInPass(Type type)
    {
        if (type == typeof(string) || type.IsCOMObject)
        {
            return true;
        }

        foreach (Type kind in PassedKinds)
        {
            if (kind.IsAssignableFrom(type))
            {
                return true;
            }
        }

        for (Type? current = type; current != null; current = current.BaseType)
        {
            if (current.IsGenericType && Array.IndexOf(PassedDefinitions, current.GetGenericTypeDefinition()) >= 0)
            {
                return true;
            }
        }

        // A finalizer releases something outside the graph, which a copy would release a second time.
        return type.GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null) is { } finalizer
            && finalizer.DeclaringType != typeof(object);
    }
}

/// <summary>The fields a copy follows, and what the runtime says about their layout.</summary>
internal static class DeepFields
{
    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>What <see cref="HasReferences"/> found for each struct; it does not depend on the registrations.</summary>
    private static readonly Dictionary<Type, bool> References = [];

    /// <summary>The instance fields of a type and of its base classes, private ones included.</summary>
    public static List<FieldInfo> Of(Type type)
    {
        List<FieldInfo> fields = [];

        for (Type? current = type; current != null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            fields.AddRange(current.GetFields(Declared));
        }

        return fields;
    }

    /// <summary>Whether a declared type holds a number and never a reference: a pointer, a function pointer, a value with no reference in it is decided elsewhere.</summary>
    public static bool IsNumber(Type declared)
        => declared.IsPointer || declared.IsByRef
#if NET8_0_OR_GREATER
            || declared.IsFunctionPointer
#endif
            || declared.IsPrimitive || declared.IsEnum;

    /// <summary>Whether a struct holds a reference anywhere in it, a string too; pointers are numbers.</summary>
    public static bool HasReferences(Type value)
    {
        lock (References)
        {
            if (References.TryGetValue(value, out bool has))
            {
                return has;
            }
        }

        bool found = Of(value).Any(field => !IsNumber(field.FieldType) && (!field.FieldType.IsValueType || HasReferences(field.FieldType)));

        lock (References)
        {
            References[value] = found;
        }

        return found;
    }

    /// <summary>The length of an inline array, or 0 for a struct that is not one.</summary>
    public static int InlineLength(Type value)
    {
        foreach (CustomAttributeData attribute in value.GetCustomAttributesData())
        {
            if (attribute.AttributeType.FullName == "System.Runtime.CompilerServices.InlineArrayAttribute"
                && attribute.ConstructorArguments is [{ Value: int length }])
            {
                return length;
            }
        }

        return 0;
    }

    /// <summary>
    /// Refuses a type with explicit layout where a field that is followed lies at the place of another:
    /// a copy of one would be read again as the other.
    /// </summary>
    public static void CheckLayout(List<FieldInfo> fields, Func<Type, bool> followed)
    {
        for (int i = 0; i < fields.Count; i++)
        {
            Type owner = fields[i].DeclaringType!;

            if (!owner.IsExplicitLayout || !followed(fields[i].FieldType))
            {
                continue;
            }

            int offset = Offset(fields[i]);

            for (int j = 0; j < fields.Count; j++)
            {
                if (j != i && fields[j].DeclaringType == owner && Offset(fields[j]) == offset)
                {
                    throw new NotSupportedException(
                        $"{Routes.Name(owner)} cannot be copied field by field: its fields {fields[i].Name} and {fields[j].Name} lie at one place. Register it with Mapper.ShareOnCopy or Mapper.CopyWith.");
                }
            }
        }
    }

    private static int Offset(FieldInfo field)
        => field.GetCustomAttribute<FieldOffsetAttribute>() is { } offset ? offset.Value : -1;
}
