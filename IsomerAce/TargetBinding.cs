using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace IsomerAce;

/// <summary>A property or field of a target type that a mapper can assign.</summary>
internal sealed class TargetMember(MemberInfo member, Type type, MethodInfo? setter, string[] sourceNames)
{
    public string Name => member.Name;

    public MemberInfo Member => member;

    public Type Type => type;

    /// <summary>The property's set method; null when the member is a field.</summary>
    public MethodInfo? Setter => setter;

    public FieldInfo? Field => member as FieldInfo;

    /// <summary>Names to look for in the source, best first.</summary>
    public string[] SourceNames => sourceNames;

    public string Describe() => $"{member.DeclaringType!.Name}.{member.Name} ({type.Name})";

    /// <summary>Whether a source gave the names, in place of the engine's.</summary>
    public bool Renamed { get; private init; }

    /// <summary>The same member, looked for under the names a source gave.</summary>
    public TargetMember With(string[] names) => new(member, type, setter, names) { Renamed = true };
}

/// <summary>
/// The names a source looks for a member under, in place of <paramref name="names"/>, best first.
/// An empty array leaves the member out.
/// </summary>
internal delegate string[] MemberNames(MemberInfo member, string[] names);

/// <summary>
/// A member that holds a collection of objects and can be added to: a list,
/// a set, or an interface that a list stands in for.
/// </summary>
/// <param name="member">The property or field.</param>
/// <param name="type">The member's type.</param>
/// <param name="element">What the collection holds.</param>
/// <param name="sourceNames">What the names of an element's values may start with, best first.</param>
/// <param name="constructor">Makes the collection, for a member that is null.</param>
/// <param name="add">Adds an element.</param>
/// <param name="addThrough">The type to cast the member's value to before adding; null when its own type can add.</param>
internal sealed class CollectionMember(
    MemberInfo member, Type type, Type element, string[] sourceNames,
    ConstructorInfo constructor, MethodInfo add, Type? addThrough)
{
    public string Name => member.Name;

    public MemberInfo Member => member;

    public Type Type => type;

    public Type Element => element;

    public string[] SourceNames => sourceNames;

    public FieldInfo? Field => member as FieldInfo;

    public MethodInfo? Getter { get; } = (member as PropertyInfo)?.GetGetMethod(nonPublic: true);

    /// <summary>The property's set method; null for a field, and for a property that can only be read.</summary>
    public MethodInfo? Setter { get; } = member is PropertyInfo property
        ? property.SetMethod
            ?? property.DeclaringType?.GetProperty(property.Name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)?.SetMethod
        : null;

    /// <summary>Whether a collection can be put in the member, for when it holds none.</summary>
    public bool CanSet => Field is { IsInitOnly: false } || Setter != null;

    public ConstructorInfo Constructor => constructor;

    public MethodInfo Add => add;

    public Type? AddThrough => addThrough;

    public string Describe() => $"{member.DeclaringType!.Name}.{member.Name}";

    /// <summary>The same member, looked for under other names.</summary>
    public CollectionMember With(string[] names) => new(member, type, element, names, constructor, add, addThrough);
}

/// <summary>A constructor picked for a source, with where each parameter comes from.</summary>
internal sealed class TargetConstructor(ConstructorInfo constructor, int[] sourceIndexes)
{
    public ConstructorInfo Constructor => constructor;

    public ParameterInfo[] Parameters { get; } = constructor.GetParameters();

    /// <summary>
    /// For a parameter that has no source of its own because it is a
    /// collection filled afterwards: it is passed its type's default.
    /// </summary>
    public const int Collected = -2;

    /// <summary>Per parameter, the index of its source; -1 to use the default value, or <see cref="Collected"/>.</summary>
    public int[] SourceIndexes => sourceIndexes;
}

/// <summary>
/// Works out what a mapper can write on a target type: which members, under
/// which source names, and through which constructor.
/// </summary>
internal static class TargetBinding
{
    private const BindingFlags AllInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly HashSet<Type> ScalarTypes =
    [
        typeof(string), typeof(decimal), typeof(DateTime), typeof(DateTimeOffset), typeof(TimeSpan),
        typeof(Guid),
#if !NETSTANDARD2_0
        typeof(DateOnly), typeof(TimeOnly),
#endif
        typeof(byte[]), typeof(object),
    ];

    /// <summary>
    /// Whether <paramref name="type"/> is a single value (a number, a string,
    /// a date, an enum, an array as PostgreSQL has them, ...) and not an object
    /// with members to fill.
    /// </summary>
    public static bool IsScalar(Type type)
        => IsSingleValue(type) || Conversions.HasCustomTarget(Nullable.GetUnderlyingType(type) ?? type);

    /// <summary>
    /// As <see cref="IsScalar"/>, for the type itself: one that only a registered conversion makes a single value
    /// has members, and can also be put together from values of its own.
    /// </summary>
    public static bool IsSingleValue(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type.IsArray || ScalarTypes.Contains(type)
#if NETSTANDARD2_0
            || TextTypes.IsDateOrTime(type)
#endif
            ;
    }

    /// <summary>
    /// Whether <paramref name="type"/> is made from one value where it is read: a single value, or a type that
    /// is its text, or a number, and has properties beside it (<see cref="TextTypes"/>).
    /// </summary>
    public static bool IsOneValue(Type type) => IsScalar(type) || TextTypes.IsKnown(Nullable.GetUnderlyingType(type) ?? type);

    /// <summary>
    /// The assignable members of <paramref name="type"/>: public properties
    /// with a setter of any visibility, public fields, and non-public members
    /// that carry a binding attribute. <c>[NotMapped]</c> members are left out.
    /// </summary>
    public static List<TargetMember> Members(Type type)
    {
        List<TargetMember> members = [];

        foreach (PropertyInfo property in type.GetProperties(AllInstance))
        {
            // A property that hides an inherited one comes first; the hidden one is skipped.
            if (property.GetIndexParameters().Length != 0
                || property.IsDefined(typeof(NotMappedAttribute))
                || !(IsPublic(property) || HasBinding(property))
                || members.Exists(m => m.Name == property.Name))
            {
                continue;
            }

            // A private setter declared on a base class is only visible through that class.
            MethodInfo? setter = property.SetMethod
                ?? property.DeclaringType?.GetProperty(property.Name, AllInstance | BindingFlags.DeclaredOnly)?.SetMethod;

            if (setter != null)
            {
                members.Add(new TargetMember(property, property.PropertyType, setter, SourceNames(property)));
            }
        }

        foreach (FieldInfo field in type.GetFields(AllInstance))
        {
            if (field.IsInitOnly
                || field.IsDefined(typeof(NotMappedAttribute))
                || field.IsDefined(typeof(CompilerGeneratedAttribute))
                || !(field.IsPublic || HasBinding(field)))
            {
                continue;
            }

            members.Add(new TargetMember(field, field.FieldType, null, SourceNames(field)));
        }

        return members;
    }

    /// <summary>
    /// The properties of <paramref name="type"/> that have a getter and no setter: not assigned, but
    /// what a constructor parameter of the same name stands for.
    /// </summary>
    /// <remarks>
    /// Only those that a constructor parameter has the name of. Asked for where a source says which members it
    /// reads, and under which names, and to tell whether a struct has a property that only a constructor sets.
    /// </remarks>
    /// <param name="type">The type.</param>
    public static List<TargetMember> ConstructorOnlyMembers(Type type)
    {
        List<TargetMember> members = [];
        HashSet<string> parameters = new(
            type.GetConstructors(AllInstance).SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.Name!),
            StringComparer.OrdinalIgnoreCase);

        foreach (PropertyInfo property in type.GetProperties(AllInstance))
        {
            if (!parameters.Contains(property.Name)
                || property.GetIndexParameters().Length != 0
                || property.GetMethod == null
                || property.IsDefined(typeof(NotMappedAttribute))
                || !(IsPublic(property) || HasBinding(property))
                || members.Exists(m => m.Name == property.Name))
            {
                continue;
            }

            MethodInfo? setter = property.SetMethod
                ?? property.DeclaringType?.GetProperty(property.Name, AllInstance | BindingFlags.DeclaredOnly)?.SetMethod;

            if (setter == null)
            {
                members.Add(new TargetMember(property, property.PropertyType, null, SourceNames(property)));
            }
        }

        return members;
    }

    /// <summary>
    /// The members of <paramref name="type"/> that hold a collection of
    /// objects which elements can be added to one at a time.
    /// </summary>
    /// <remarks>
    /// A <see cref="List{T}"/>, or an interface a list satisfies, gets a
    /// list. Any other class needs a parameterless constructor and
    /// <see cref="ICollection{T}"/>. Arrays are left out: they cannot grow.
    /// The member need not be settable when its constructor fills it.
    /// </remarks>
    public static List<CollectionMember> Collections(Type type)
    {
        List<CollectionMember> members = [];

        foreach (PropertyInfo property in type.GetProperties(AllInstance))
        {
            if (property.GetIndexParameters().Length == 0
                && property.GetMethod != null
                && !property.IsDefined(typeof(NotMappedAttribute))
                && (IsPublic(property) || HasBinding(property))
                && !members.Exists(m => m.Name == property.Name)
                && Collection(property, property.PropertyType) is CollectionMember member)
            {
                members.Add(member);
            }
        }

        foreach (FieldInfo field in type.GetFields(AllInstance))
        {
            if (!field.IsDefined(typeof(NotMappedAttribute))
                && !field.IsDefined(typeof(CompilerGeneratedAttribute))
                && (field.IsPublic || HasBinding(field))
                && Collection(field, field.FieldType) is CollectionMember member)
            {
                members.Add(member);
            }
        }

        return members;
    }

    private static CollectionMember? Collection(MemberInfo member, Type type)
    {
        if (type.IsArray
            || CollectionMaps.ElementType(type) is not Type element
            || element.IsAbstract || element.IsInterface
            || !SourceBinding.IsObject(element)
            || (element.IsValueType && Key(element) == null))
        {
            // Without a key a struct is an entry, a pair or a tuple.
            return null;
        }

        Type list = typeof(List<>).MakeGenericType(element);
        Type collection = typeof(ICollection<>).MakeGenericType(element);
        MethodInfo addToCollection = collection.GetMethod(nameof(ICollection<int>.Add))!;

        if (type == list)
        {
            return new CollectionMember(member, type, element, SourceNames(member),
                list.GetConstructor(Type.EmptyTypes)!, list.GetMethod(nameof(List<int>.Add))!, null);
        }

        if (type.IsAssignableFrom(list))
        {
            return new CollectionMember(member, type, element, SourceNames(member),
                list.GetConstructor(Type.EmptyTypes)!, addToCollection, collection.IsAssignableFrom(type) ? null : collection);
        }

        if (type.IsClass && !type.IsAbstract && collection.IsAssignableFrom(type)
            && type.GetConstructor(Type.EmptyTypes) is ConstructorInfo constructor)
        {
            return new CollectionMember(member, type, element, SourceNames(member), constructor,
                type.GetMethod(nameof(ICollection<int>.Add), BindingFlags.Public | BindingFlags.Instance, [element]) ?? addToCollection,
                null);
        }

        return null;
    }

    /// <summary>
    /// The members that identify an object of <paramref name="type"/>, each as
    /// the names to look for in a source: those marked <c>[Key]</c>; failing
    /// that the member named Id, or the class name followed by Id. Null when
    /// there is none.
    /// </summary>
    /// <param name="type">The type whose key is wanted.</param>
    /// <param name="names">The names a source looks the members under; null for the engine's own. A key member it leaves out has no names.</param>
    public static string[][]? Key(Type type, MemberNames? names = null)
    {
        List<MemberInfo> candidates = [];

        foreach (PropertyInfo property in type.GetProperties(AllInstance))
        {
            if (property.GetIndexParameters().Length == 0 && !candidates.Exists(m => m.Name == property.Name))
            {
                candidates.Add(property);
            }
        }

        candidates.AddRange(type.GetFields(AllInstance).Where(field => !field.IsDefined(typeof(CompilerGeneratedAttribute))));

        List<MemberInfo> marked = candidates.FindAll(member => member.IsDefined(typeof(KeyAttribute), false));

        if (marked.Count > 0)
        {
            return [.. marked.Select(member => SourceNames(member, names))];
        }

        // List`1 is named List.
        string className = type.Name.Split('`')[0];

        foreach (string name in (string[])["Id", className + "Id"])
        {
            MemberInfo? named = candidates.Find(member
                => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase)
                    && (member is FieldInfo { IsPublic: true } || (member is PropertyInfo property && IsPublic(property))));

            if (named != null)
            {
                return [SourceNames(named, names)];
            }
        }

        return null;
    }

    /// <summary>
    /// Picks the constructor to build <paramref name="type"/> with. A public
    /// parameterless one wins. Otherwise the constructor with the most
    /// parameters whose every parameter has a source or a default value.
    /// Returns null for a value type that is simply zero-initialised.
    /// </summary>
    /// <remarks>
    /// A parameter that is an object built from prefixed values counts only where no constructor can do
    /// without one, for a type that a constructor has to make: a class, or a struct with a property that only
    /// a constructor sets.
    /// </remarks>
    /// <param name="type">The type to construct.</param>
    /// <param name="members">The type's assignable members.</param>
    /// <param name="findSource">Index of the first named source that exists, or -1.</param>
    /// <param name="findObject">Index of the object a parameter can be built as, or -1.</param>
    /// <param name="sourceDescription">What the sources are, for the error message.</param>
    /// <param name="byMembers">As that of <see cref="UsableConstructor"/>.</param>
    /// <param name="left">Members that a source leaves out, by name; a parameter that matches one has no source. Null for none.</param>
    /// <param name="fits">As that of <see cref="UsableConstructor"/>, for a type that is its text.</param>
    public static TargetConstructor? ChooseConstructor(
        Type type, List<TargetMember> members, Func<IEnumerable<string>, int> findSource, Func<ParameterInfo, int> findObject,
        string sourceDescription, bool byMembers, HashSet<string>? left = null, Func<ParameterInfo, int, int>? fits = null)
    {
        if (type.IsAbstract || type.IsInterface)
        {
            throw new InvalidOperationException($"{type} cannot be built: it is abstract.");
        }

        if (UsableConstructor(type, members, findSource, null, byMembers, left, TextTypes.IsKnown(type) ? fits : null) is { } usable)
        {
            return usable;
        }

        if ((!type.IsValueType || ConstructorOnlyMembers(type).Count > 0)
            && UsableConstructor(type, members, findSource, findObject, byMembers: true, left) is { } withObjects)
        {
            return withObjects;
        }

        if (type.IsValueType)
        {
            return null;
        }

        throw new InvalidOperationException(
            $"{type} cannot be built: it has no parameterless constructor, and no constructor "
            + $"whose parameters can all be filled from {sourceDescription}."
            + (TextTypes.LacksReader(type) ? " " + TextTypes.Advice(type) : string.Empty));
    }

    /// <summary>
    /// The constructor <see cref="ChooseConstructor"/> picks, or null when there is none whose every
    /// parameter has a source or a default value.
    /// </summary>
    /// <param name="type">The type to construct.</param>
    /// <param name="members">The type's assignable members.</param>
    /// <param name="findSource">Index of the first named source that exists, or -1.</param>
    /// <param name="findObject">Index of the object a parameter without a source can be built as, or -1; null to build none.</param>
    /// <param name="byMembers">
    /// Whether, of two constructors that take as many parameters, the one that takes what the type's members hold is
    /// tried first: where the values are those of the members. Else they are tried as they are declared.
    /// </param>
    /// <param name="left">Members that a source leaves out, by name; a parameter that matches one has no source. Null for none.</param>
    /// <param name="fits">
    /// How well the source of an index can be read as a parameter: 0 for not at all, 1 by a conversion, 2 as it is. A
    /// constructor whose every source can be read is taken before one that takes a value it cannot be given, and of
    /// those with as many parameters one that takes every value as it is. Null to take the first.
    /// </param>
    public static TargetConstructor? UsableConstructor(
        Type type, List<TargetMember> members, Func<IEnumerable<string>, int> findSource, Func<ParameterInfo, int>? findObject,
        bool byMembers, HashSet<string>? left, Func<ParameterInfo, int, int>? fits = null)
    {
        // A type that is its text has nothing to set afterwards: what it is made of are a constructor's parameters.
        ConstructorInfo? parameterless = type.GetConstructor(Type.EmptyTypes);
        if (parameterless != null && !TextTypes.IsRead(type))
        {
            return new TargetConstructor(parameterless, []);
        }

        ConstructorInfo[] constructors = type.GetConstructors();
        if (constructors.Length == 0)
        {
            if (type.IsValueType)
            {
                return null;
            }

            constructors = type.GetConstructors(AllInstance);
        }

        TargetConstructor? first = null;
        TargetConstructor? fitting = null;

        foreach (ConstructorInfo constructor in constructors
            .Where(c => !Array.Exists(c.GetParameters(), parameter => IsOnStackOnly(parameter.ParameterType)))
            .OrderByDescending(c => c.GetParameters().Length)
            .ThenByDescending(c => !byMembers ? 0 : c.GetParameters().Count(p => HoldsParameter(members, p))))
        {
            ParameterInfo[] parameters = constructor.GetParameters();

            if (fitting != null && fitting.Parameters.Length > parameters.Length)
            {
                break;
            }

            int[] sourceIndexes = new int[parameters.Length];
            bool usable = true;

            for (int i = 0; i < parameters.Length && usable; i++)
            {
                sourceIndexes[i] = findSource(SourceNames(parameters[i], members, left));

                if (sourceIndexes[i] == -1 && findObject != null)
                {
                    sourceIndexes[i] = findObject(parameters[i]);
                }

                usable = sourceIndexes[i] != -1 || HasDefault(parameters[i]);
            }

            if (usable)
            {
                TargetConstructor found = new(constructor, sourceIndexes);
                first ??= found;

                switch (fits == null ? 2 : parameters.Zip(sourceIndexes, (parameter, index) => index < 0 ? 2 : fits(parameter, index)).DefaultIfEmpty(2).Min())
                {
                    case 2:
                        return found;

                    case 1:
                        fitting ??= found;
                        break;
                }
            }
        }

        return fitting ?? first;
    }

    /// <summary>
    /// For a type that has no usable constructor (<see cref="UsableConstructor"/>): the public constructor whose
    /// every parameter stands for a member of the type, as those of a record do, and that has the most of them
    /// filled. The others are passed their type's default. Null when there is none with a source at all.
    /// </summary>
    /// <param name="type">The type to construct.</param>
    /// <param name="members">The type's assignable members.</param>
    /// <param name="findSource">Index of the first named source that exists, or -1.</param>
    /// <param name="findObject">Index of the object a parameter without a source can be built as, or -1.</param>
    /// <param name="left">Members that a source leaves out, by name; a parameter that matches one has no source.</param>
    public static TargetConstructor? PartlyFilled(
        Type type, List<TargetMember> members, Func<IEnumerable<string>, int> findSource, Func<ParameterInfo, int> findObject, HashSet<string> left)
    {
        TargetConstructor? best = null;
        int most = 0;

        foreach (ConstructorInfo constructor in type.GetConstructors().Where(c => IsOfMembers(type, c)))
        {
            int[] sourceIndexes = [.. constructor.GetParameters().Select(parameter
                => findSource(SourceNames(parameter, members, left)) is >= 0 and int index ? index : findObject(parameter))];
            int filled = sourceIndexes.Count(index => index >= 0);

            if (filled > most)
            {
                best = new TargetConstructor(constructor, sourceIndexes);
                most = filled;
            }
        }

        return best;
    }

    /// <summary>Whether each parameter of <paramref name="constructor"/> has the name of a member of <paramref name="type"/> that can be read: what it is given is what the object shows.</summary>
    private static bool IsOfMembers(Type type, ConstructorInfo constructor)
    {
        List<MemberInfo> readable = SourceBinding.Readable(type);
        return Array.TrueForAll(constructor.GetParameters(), parameter
            => readable.Exists(member => string.Equals(member.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Whether no source has a value of <paramref name="type"/>: a span, a pointer or a reference.</summary>
    private static bool IsOnStackOnly(Type type)
        => type.IsByRef || type.IsPointer
            || (type.IsValueType && type.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute"));

    private static bool HoldsParameter(List<TargetMember> members, ParameterInfo parameter)
        => members.Exists(m => m.Type == parameter.ParameterType && string.Equals(m.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Source names for a constructor parameter: those of the member with the
    /// parameter's name (a record's property, with its attributes), then the name itself. Where no member can be set,
    /// the property that shows the parameter has its name as the caller writes it: a dictionary can have the key Id for id.
    /// None for a parameter that matches a member the source leaves out.
    /// </summary>
    private static IEnumerable<string> SourceNames(ParameterInfo parameter, List<TargetMember> members, HashSet<string>? left)
    {
        if (left != null && left.Contains(parameter.Name!))
        {
            return [];
        }

        TargetMember? member = members.Find(m => string.Equals(m.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));

        // A source that gave the member other names means them: the parameter's own name is not tried.
        return member == null ? [parameter.Name!, .. SourceBinding.Readable(parameter.Member.DeclaringType!)
                .Select(shown => shown.Name).Where(name => name != parameter.Name && string.Equals(name, parameter.Name, StringComparison.OrdinalIgnoreCase))]
            : member.Renamed ? [.. member.SourceNames]
            : [.. member.SourceNames, parameter.Name!];
    }

    private static string[] SourceNames(MemberInfo member, MemberNames? rename)
    {
        string[] names = SourceNames(member);
        return rename == null ? names : rename(member, names);
    }

    private static string[] SourceNames(MemberInfo member)
    {
        List<string> names = [];

        foreach (SourceNameAttribute binding in member.GetCustomAttributes<SourceNameAttribute>(false))
        {
            names.Add(binding.Name);
        }

        if (member.GetCustomAttribute<ColumnAttribute>(false)?.Name is string columnName)
        {
            names.Add(columnName);
        }

        names.Add(member.Name);
        return [.. names];
    }

    /// <summary>
    /// Whether a constructor parameter declares a default value. A struct's <c>default</c> is one,
    /// though some runtimes cannot read its constant.
    /// </summary>
    /// <param name="parameter">The constructor parameter.</param>
    private static bool HasDefault(ParameterInfo parameter)
    {
        try
        {
            return parameter.HasDefaultValue;
        }
        catch (FormatException)
        {
            return true;
        }
    }

    /// <summary>
    /// The value a constructor parameter has when nothing is passed for it, as the parameter's own
    /// type holds it; null when it declares none, or declares the type's default (null,
    /// <c>default</c>), which is what a missing argument gets anyway.
    /// </summary>
    /// <param name="parameter">The constructor parameter.</param>
    public static object? DeclaredDefault(ParameterInfo parameter)
    {
        object? value;

        try
        {
            value = parameter.HasDefaultValue ? parameter.DefaultValue : null;
        }
        catch (FormatException)
        {
            // The metadata holds no constant a runtime can read for a struct's `default`: the type's default is the declared one.
            return null;
        }

        if (value is null or DBNull or Missing)
        {
            return null;
        }

        Type type = parameter.ParameterType;
        Type core = Nullable.GetUnderlyingType(type) ?? type;

        // The metadata holds the number an enum is written as; a nullable's default is held as its value.
        if (core.IsEnum && value.GetType() != core)
        {
            return Enum.ToObject(core, value);
        }

        if (core.IsInstanceOfType(value))
        {
            return value;
        }

        try
        {
            return Convert.ChangeType(value, core, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception error) when (error is InvalidCastException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static bool HasBinding(MemberInfo member)
        => member.IsDefined(typeof(SourceNameAttribute), false) || member.IsDefined(typeof(ColumnAttribute), false);

    private static bool IsPublic(PropertyInfo property)
        => property.GetMethod?.IsPublic == true || property.SetMethod?.IsPublic == true;
}
