using System.Reflection;

namespace IsomerAce;

/// <summary>How one value of a target comes about.</summary>
internal abstract record ValuePlan;

/// <summary>A source value, read and converted.</summary>
/// <param name="Value">What to read.</param>
/// <param name="To">The type to end up with.</param>
/// <param name="Target">What it is for, in words: "Customer.Name (String)".</param>
/// <param name="Boxed">Whether to read the value's boxed form and not its typed one.</param>
/// <param name="Conversion">
/// From the value's type to <paramref name="To"/>, nullable wrappers aside.
/// A <see cref="ConversionKind.Runtime"/> conversion gives <paramref name="To"/> itself, nullable or not.
/// </param>
internal sealed record ReadPlan(SourceValue Value, Type To, string Target, bool Boxed, ValueConversion Conversion) : ValuePlan
{
    /// <summary>
    /// For a collection: the static method with no parameters that makes an empty one of <see cref="To"/>,
    /// which a null value is read as. Null for every other read.
    /// </summary>
    public MethodInfo? EmptyForNull { get; init; }

    /// <summary>
    /// Whether the conversion can find that there is nothing to convert: a
    /// null that the target type cannot hold as it is.
    /// </summary>
    public bool MaySkip
        => !Boxed
            && EmptyForNull == null
            && !ValueConversion.IsAssignable(Value.Type, To)
            && (Nullable.GetUnderlyingType(Value.Type) != null || (!Value.Type.IsValueType && Value.CanBeNull));
}

/// <summary>An object built from the values named with its member's name in front.</summary>
internal sealed record BuildPlan(ObjectPlan Object) : ValuePlan;

/// <summary>What tells one object of a class from another: the values of its key members.</summary>
/// <param name="Parts">One read per key member, each in the type the source has it.</param>
internal sealed record KeyPlan(ReadPlan[] Parts)
{
    /// <summary>The key as one value: the part itself, or a tuple of the parts.</summary>
    public Type Type { get; } = Parts.Length == 1
        ? Parts[0].To
        : System.Type.GetType($"System.ValueTuple`{Parts.Length}")!.MakeGenericType([.. Parts.Select(part => part.To)]);
}

/// <summary>
/// A collection member that takes one element from each source item that
/// has one: the lines of an order, from rows that each hold one line.
/// </summary>
/// <param name="Member">The collection.</param>
/// <param name="Prefix">What the names of the element's values start with.</param>
/// <param name="Element">How an element is built, from the values named with the prefix in front.</param>
/// <param name="MayRepeat">
/// Whether one element can come in several items, because another collection
/// is read from the same items. It is then recognised by its key.
/// </param>
internal sealed record CollectPlan(CollectionMember Member, string Prefix, ObjectPlan Element, bool MayRepeat);

/// <summary>A value fixed when the mapper is generated: a parameter's default.</summary>
internal sealed record ConstantPlan(object Value, Type Type) : ValuePlan;

/// <summary>What the mapper's result is made from.</summary>
internal abstract record TargetPlan;

/// <summary>One value, converted: a number from the first column, a list from a list.</summary>
internal sealed record SinglePlan(ReadPlan Value) : TargetPlan;

/// <summary>A tuple filled by position.</summary>
internal sealed record TuplePlan(Type Target, (FieldInfo Item, ReadPlan Value)[] Items) : TargetPlan;

/// <summary>An object: its constructor's arguments, then its members.</summary>
/// <param name="Target">The class or struct to build.</param>
/// <param name="Constructor">Null for a struct that is simply zero-initialised, and when an existing object is filled.</param>
/// <param name="Arguments">Per constructor parameter its value; null to pass the type's default.</param>
/// <param name="Members">The members to assign after construction.</param>
/// <param name="Unmapped">The members nothing was found for.</param>
internal sealed record ObjectPlan(
    Type Target, ConstructorInfo? Constructor, ValuePlan?[] Arguments, MemberPlan[] Members, string[] Unmapped) : TargetPlan
{
    /// <summary>The members collected across source items. Empty for most objects.</summary>
    public CollectPlan[] Collections { get; init; } = [];

    /// <summary>What tells this object from another; null when nothing does, or nothing needs to.</summary>
    public KeyPlan? Key { get; init; }
}

internal sealed record MemberPlan(TargetMember Member, ValuePlan Value);

/// <summary>
/// Decides what a target is built from, for any source. The rules live here
/// once; the back ends only write down what the plan says.
/// </summary>
/// <remarks>
/// For an object: the constructor is the parameterless one, else the largest
/// whose parameters all have a source or a default. Each remaining member
/// takes the source value its names refer to. A member that is an object and
/// has no value of its own is built from the values named with its name in
/// front (Customer from CustomerName, CustomerId), up to
/// <see cref="MaxDepth"/> objects deep. Members without any of these are left alone.
/// <para>
/// From a source that folds (<see cref="MapSource.Folds"/>), a member that is
/// a collection of objects is collected: each source item gives one element,
/// built from the values named with the member's name in front (Lines from
/// LinesId, LinesProduct). Items with the same key are then one object, so
/// the rows of a join become orders that each hold their lines. The key is
/// the members marked <c>[Key]</c>, else the member named Id or, for an
/// Order, OrderId. It is the element's key in the source (LinesId) that
/// makes the member a collection; without it the member is left alone.
/// </para>
/// </remarks>
internal static class Planner
{
    /// <summary>A type as a message names it: a nullable value type as its value type with a question mark.</summary>
    private static string TypeName(Type type)
        => Nullable.GetUnderlyingType(type) is Type core ? core.Name + "?" : type.Name;

    /// <summary>How many objects deep the reverse of flattening builds.</summary>
    private const int MaxDepth = 4;

    public static TargetPlan Plan(Type target, MapSource source, MapOptions options)
    {
        Builder builder = new(source, options);

        if (source.IsSingle(target))
        {
            return new SinglePlan(builder.Read(source.Single(target), target, TypeName(target), target));
        }

        if (source.Ordered is { } ordered && IsTuple(target))
        {
            FieldInfo[] items = [.. target.GetFields().Where(field => field.Name.StartsWith("Item", StringComparison.Ordinal))];

            return new TuplePlan(target,
            [
                .. items.Take(ordered.Count).Select((item, i) =>
                    (item, builder.Read(ordered[i], item.FieldType, $"{item.Name} ({item.FieldType.Name})", target))),
            ]);
        }

        ObjectPlan plan = builder.Object(target, construct: true);

        if (plan.Collections.Length == 0)
        {
            return plan;
        }

        if (plan.Key == null)
        {
            // Say what started it: the value may be there by coincidence.
            CollectPlan first = plan.Collections[0];
            throw new InvalidOperationException(
                $"{first.Member.Describe()} is collected across items, because {source.Description} has {first.Prefix}{builder.KeyNames(first.Member.Element)![0][^1]}, "
                + $"but nothing tells one {target.Name} from another. {builder.WhyNoKey(target, "")} "
                + "Where no collection is meant, ignore the member in the pair's configuration.");
        }

        return Marked(plan, repeatsOutside: false);
    }

    /// <summary>
    /// Says of each collection whether its elements can repeat: they do when
    /// another collection is read from the same items, beside it, beside one
    /// of the objects it is in, or inside its own elements. They are then
    /// recognised by their key, which every element has.
    /// </summary>
    private static ObjectPlan Marked(ObjectPlan plan, bool repeatsOutside)
    {
        if (plan.Collections.Length == 0)
        {
            return plan;
        }

        bool beside = repeatsOutside || plan.Collections.Length > 1;

        return plan with
        {
            Collections =
            [
                .. plan.Collections.Select(collection =>
                {
                    ObjectPlan element = collection.Element;
                    bool mayRepeat = beside || element.Collections.Length > 0;

                    return collection with { MayRepeat = mayRepeat, Element = Marked(element, beside) };
                }),
            ],
        };
    }

    /// <summary>How <paramref name="value"/> of <paramref name="source"/> is read as a <paramref name="to"/>.</summary>
    /// <param name="source">The source the value is of.</param>
    /// <param name="value">What to read.</param>
    /// <param name="to">The type to end up with.</param>
    /// <param name="description">What the read is for, in words.</param>
    /// <param name="target">The type the read is part of, for the message when there is no conversion.</param>
    public static ReadPlan Read(MapSource source, SourceValue value, Type to, string description, Type target)
        => new Builder(source, MapOptions.None).Read(value, to, description, target);

    /// <summary>The plan for setting the members of an object that exists already.</summary>
    public static ObjectPlan Members(Type target, MapSource source, MapOptions options)
        => new Builder(source, options).Object(target, construct: false);

    private static bool IsTuple(Type type)
        => type.IsValueType && type.FullName!.StartsWith("System.ValueTuple`", StringComparison.Ordinal);

    private sealed class Builder(MapSource source, MapOptions options)
    {
        /// <summary>Values that have a member already, for sources that read each value once.</summary>
        private readonly HashSet<SourceValue> _taken = [];

        /// <param name="target">The class or struct to plan.</param>
        /// <param name="construct">Whether the object is made here, as opposed to being there already.</param>
        /// <param name="prefix">What the names of this object's values start with; empty for the outermost object.</param>
        /// <param name="depth">How many objects deep this one is.</param>
        public ObjectPlan Object(Type target, bool construct, string prefix = "", int depth = 1)
        {
            HashSet<string>? left = source.NamesMembers ? new(StringComparer.OrdinalIgnoreCase) : null;
            List<TargetMember> members = Members(target, left).FindAll(member => !options.Ignored.Contains(member.Name));
            HashSet<string> constructed = new(StringComparer.OrdinalIgnoreCase);
            bool collects = construct && source.Folds && !target.IsValueType;
            List<CollectionMember> collectable = collects ? Collections(target, left) : [];
            ConstructorInfo? constructorInfo = null;
            ValuePlan?[] arguments = [];

            if (construct)
            {
                List<SourceValue> found = [];

                TargetConstructor? constructor = TargetBinding.ChooseConstructor(target, [.. members, .. ConstructorMembers(target, left)], names =>
                {
                    if (Own(names, prefix, target) is not SourceValue value)
                    {
                        // A collection that will be collected is passed empty, and filled afterwards.
                        return collectable.Exists(member => names.Contains(member.Name, StringComparer.OrdinalIgnoreCase)
                            && ElementPrefix(member, prefix) != null)
                            ? TargetConstructor.Collected
                            : -1;
                    }

                    found.Add(value);
                    return found.Count - 1;
                }, source.Description, left);

                if (constructor != null)
                {
                    ParameterInfo[] parameters = constructor.Parameters;
                    constructorInfo = constructor.Constructor;
                    arguments = new ValuePlan?[parameters.Length];

                    for (int i = 0; i < parameters.Length; i++)
                    {
                        if (constructor.SourceIndexes[i] >= 0)
                        {
                            SourceValue value = found[constructor.SourceIndexes[i]];
                            constructed.Add(parameters[i].Name!);
                            _taken.Add(value);
                            arguments[i] = ReadMember(value, parameters[i].ParameterType,
                                $"parameter '{parameters[i].Name}' of {target.Name}", target);
                        }
                        else if (TargetBinding.DeclaredDefault(parameters[i]) is { } constant)
                        {
                            arguments[i] = new ConstantPlan(constant, parameters[i].ParameterType);
                        }
                    }
                }
            }

            List<MemberPlan> plans = [];
            List<TargetMember> remaining = [];

            // Members with a value of their own first: they have first claim on it.
            foreach (TargetMember member in members)
            {
                if (constructed.Contains(member.Name))
                {
                    continue;
                }

                if (Own(member.SourceNames, prefix, target) is SourceValue value)
                {
                    _taken.Add(value);
                    plans.Add(new MemberPlan(member, ReadMember(value, member.Type, member.Describe(), target)));
                }
                else
                {
                    remaining.Add(member);
                }
            }

            List<string> unmapped = [];

            foreach (TargetMember member in remaining)
            {
                string[] nestedNames = OwnNames(member.Member);

                if (nestedNames.Length > 0 && Nested(member.Type, prefix + nestedNames[0], depth + 1) is ObjectPlan nested)
                {
                    plans.Add(new MemberPlan(member, new BuildPlan(nested)));
                }
                else
                {
                    unmapped.Add(member.Name);
                }
            }

            CollectPlan[] collections = [];
            KeyPlan? key = null;

            if (collects)
            {
                collections = Collections(collectable, prefix, depth, plans, constructed);
                unmapped.RemoveAll(name => Array.Exists(collections, collection => collection.Member.Name == name));

                // An element is recognised by its key, and so is whatever holds collections.
                if (prefix.Length > 0 || collections.Length > 0)
                {
                    key = Key(target, prefix);
                }
            }

            return new ObjectPlan(target, constructorInfo, arguments, [.. plans], [.. unmapped])
            {
                Collections = collections,
                Key = key,
            };
        }

        /// <summary>How a source that says so renames and leaves out members; null for the engine's own names.</summary>
        private MemberNames? Rename => source.NamesMembers ? source.NamesOf : null;

        /// <summary>The key of <paramref name="type"/> as the source names its members; see <see cref="TargetBinding.Key"/>.</summary>
        public string[][]? KeyNames(Type type) => TargetBinding.Key(type, Rename);

        /// <summary>
        /// The assignable members of <paramref name="type"/>, under the names the source looks for them.
        /// Those it leaves out are not listed; their names are put in <paramref name="left"/>.
        /// </summary>
        private List<TargetMember> Members(Type type, HashSet<string>? left = null)
            => Renamed(TargetBinding.Members(type), left);

        /// <summary>
        /// The properties that only a constructor parameter sets, under the names the source looks for them, for
        /// a source that says so: the parameter stands for the property. None for any other source, and for
        /// a type that its parameterless constructor builds.
        /// </summary>
        private List<TargetMember> ConstructorMembers(Type type, HashSet<string>? left)
            => Rename == null || type.GetConstructor(Type.EmptyTypes) != null ? [] : Renamed(TargetBinding.ConstructorOnlyMembers(type), left);

        private List<TargetMember> Renamed(List<TargetMember> members, HashSet<string>? left)
        {
            if (Rename is not { } rename)
            {
                return members;
            }

            List<TargetMember> kept = [];

            foreach (TargetMember member in members)
            {
                string[] names = rename(member.Member, member.SourceNames);

                if (names.Length == 0)
                {
                    left?.Add(member.Name);
                }
                else
                {
                    kept.Add(names.SequenceEqual(member.SourceNames) ? member : member.With(names));
                }
            }

            return kept;
        }

        /// <summary>
        /// The name a member is looked for under as a nested object's prefix, or as a value inside
        /// one: its own name only, as the source's names for it; none when the source leaves it out.
        /// </summary>
        private string[] OwnNames(MemberInfo member) => Rename is { } rename ? rename(member, [member.Name]) : [member.Name];

        /// <summary>The collection members of <paramref name="type"/>, as <see cref="Members"/> gives the others.</summary>
        private List<CollectionMember> Collections(Type type, HashSet<string>? left = null)
        {
            List<CollectionMember> members = TargetBinding.Collections(type);

            if (Rename is not { } rename)
            {
                return members;
            }

            List<CollectionMember> kept = [];

            foreach (CollectionMember member in members)
            {
                string[] names = rename(member.Member, member.SourceNames);

                if (names.Length == 0)
                {
                    left?.Add(member.Name);
                }
                else
                {
                    kept.Add(member.With(names));
                }
            }

            return kept;
        }

        private static IEnumerable<string> Prefixed(IEnumerable<string> names, string prefix)
            => prefix.Length == 0 ? names : names.Select(name => prefix + name);

        /// <summary>
        /// The value for a member or parameter of the object under
        /// <paramref name="prefix"/>. The outermost object has first claim on
        /// every value; an element only gets what nothing has taken.
        /// </summary>
        private SourceValue? Own(IEnumerable<string> names, string prefix, Type target)
            => names.Any() && Lookup(Prefixed(names, prefix), target) is SourceValue value && !(prefix.Length > 0 && _taken.Contains(value))
                ? value
                : null;

        /// <summary>
        /// The prefix under which the source has an element of
        /// <paramref name="member"/>, or null. It has one when it has the
        /// element's key there (LinesId for Lines), not taken by anything
        /// else. The key is what makes the member a collection: a value that
        /// merely starts with the member's name (LinesTotal) does not.
        /// </summary>
        private string? ElementPrefix(CollectionMember member, string prefix)
        {
            foreach (string name in member.SourceNames)
            {
                if (Key(member.Element, prefix + name) is { } key && !Array.Exists(key.Parts, part => _taken.Contains(part.Value)))
                {
                    return prefix + name;
                }
            }

            return null;
        }

        /// <summary>
        /// Those of the collection members that the source has element values
        /// for, each with the plan for one element.
        /// </summary>
        private CollectPlan[] Collections(
            List<CollectionMember> collectable, string prefix, int depth, List<MemberPlan> planned, HashSet<string> constructed)
        {
            List<CollectPlan> found = [];
            List<CollectionMember> left = [];

            foreach (CollectionMember member in collectable)
            {
                if (options.Ignored.Contains(member.Name)
                    || constructed.Contains(member.Name)
                    || planned.Exists(plan => plan.Member.Name == member.Name))
                {
                    continue;
                }

                if (ElementPrefix(member, prefix) is not string elementPrefix)
                {
                    left.Add(member);
                    continue;
                }

                if (depth >= MaxDepth)
                {
                    // Leaving it out would give lists that are silently empty.
                    throw new InvalidOperationException(
                        $"{member.Describe()} is {depth} objects deep, and collections are read at most {MaxDepth - 1} deep. "
                        + $"Leave the columns that start with {elementPrefix} out of {source.Description}, or read them in a query of their own.");
                }

                ObjectPlan element = Object(member.Element, construct: true, elementPrefix, depth + 1);
                found.Add(new CollectPlan(member, elementPrefix, element, MayRepeat: false));
            }

            if (found.Count > 0 || prefix.Length > 0)
            {
                RefuseValuesWithoutAKey(left, prefix, found);
            }

            return [.. found];
        }

        /// <summary>
        /// Where items are folded, a collection that is left alone although
        /// the source has values for its elements is most likely joined in
        /// without its key. The join then repeats the items once per such
        /// element, and what is collected beside it would come out several
        /// times. Leaving it out silently would give wrong lists.
        /// </summary>
        private void RefuseValuesWithoutAKey(List<CollectionMember> left, string prefix, List<CollectPlan> found)
        {
            foreach (CollectionMember member in left)
            {
                foreach (string name in member.SourceNames)
                {
                    if (HasValues(member.Element, prefix + name))
                    {
                        string beside = found.Count > 0 ? found[0].Member.Describe() : $"its {member.Describe().Split('.')[0]}";

                        throw new InvalidOperationException(
                            $"{member.Describe()} has values in {source.Description} but no key there, while {beside} is collected from the same items. "
                            + $"{WhyNoKey(member.Element, prefix + name)} Or leave the values that start with {prefix + name} out.");
                    }
                }
            }
        }

        /// <summary>
        /// Whether the source has a value that nothing has taken for a member
        /// or constructor parameter of <paramref name="type"/> under
        /// <paramref name="prefix"/>.
        /// </summary>
        private bool HasValues(Type type, string prefix)
        {
            bool Free(IEnumerable<string> names) => source.Find(Prefixed(names, prefix)) is SourceValue value && !_taken.Contains(value);

            return Members(type).Exists(member => Free(member.SourceNames))
                || type.GetConstructors().Any(constructor => constructor.GetParameters().Any(parameter => Free([parameter.Name!])));
        }

        /// <summary>
        /// For the error when an object that needs a key has none: what is
        /// missing, in words. No key member, a key that is not in the source,
        /// or one of a type that values cannot be told apart by.
        /// </summary>
        public string WhyNoKey(Type target, string prefix)
        {
            if (KeyNames(target) is not { Length: > 0 } members)
            {
                return $"Mark the member that identifies a {target.Name} with [Key], or name it Id.";
            }

            if (members.Length > 7)
            {
                return $"The key of {target.Name} has {members.Length} parts; at most 7 are supported.";
            }

            foreach (string[] names in members)
            {
                if (names.Length == 0)
                {
                    return $"A member of its key is left out of {source.Description}.";
                }

                string name = prefix + names[^1];

                if (source.Find(Prefixed(names, prefix)) is not SourceValue value)
                {
                    return $"Its key is not in {source.Description}: include {name}.";
                }

                if (!IsKeyType(value.Type))
                {
                    return $"Its key {name} is a {value.Type.Name} there, which cannot be compared: a key must be a number, text, a date, a Guid or another value type.";
                }
            }

            return "Its key could not be read.";
        }

        /// <summary>
        /// Values of these types are told apart by what they hold. An
        /// <see cref="object"/> holds a value of its own class (a dictionary's
        /// values): the number 1 and the text "1" are then different keys.
        /// </summary>
        private static bool IsKeyType(Type type)
            => type == typeof(string) || type == typeof(object) || type.IsValueType;

        /// <summary>
        /// The key of <paramref name="target"/> as the source has it, or null
        /// when the class names none, the source lacks a part of it, or a part
        /// is of a type that values cannot be told apart by.
        /// </summary>
        private KeyPlan? Key(Type target, string prefix)
        {
            if (KeyNames(target) is not { Length: > 0 and <= 7 } members)
            {
                return null;
            }

            ReadPlan[] parts = new ReadPlan[members.Length];

            for (int i = 0; i < members.Length; i++)
            {
                if (members[i].Length == 0 || source.Find(Prefixed(members[i], prefix)) is not SourceValue value || !IsKeyType(value.Type))
                {
                    return null;
                }

                // A part the source has as a nullable value is read as the value; null is "no key".
                parts[i] = Read(value, Nullable.GetUnderlyingType(value.Type) ?? value.Type, $"the key of {target.Name}", target);
            }

            return new KeyPlan(parts);
        }

        /// <summary>
        /// The plan for an object of <paramref name="type"/> from the values
        /// whose names start with <paramref name="prefix"/>, or null when
        /// there are none or the type cannot be built that way.
        /// </summary>
        private ObjectPlan? Nested(Type type, string prefix, int depth)
        {
            if (!source.HasPrefixedValues || depth > MaxDepth
                || !SourceBinding.IsObject(type) || type.IsValueType || type.IsAbstract
                || type.GetConstructor(Type.EmptyTypes) is not ConstructorInfo constructor)
            {
                return null;
            }

            List<MemberPlan> plans = [];

            foreach (TargetMember member in TargetBinding.Members(type))
            {
                string[] names = OwnNames(member.Member);

                if (names.Length == 0)
                {
                    continue;
                }

                string name = prefix + names[0];

                if (Lookup(Prefixed(names, prefix), type) is SourceValue value && !(source.ReadsInOrder && _taken.Contains(value)))
                {
                    _taken.Add(value);
                    plans.Add(new MemberPlan(member, ReadMember(value, member.Type, member.Describe(), type)));
                }
                else if (Nested(member.Type, name, depth + 1) is ObjectPlan nested)
                {
                    plans.Add(new MemberPlan(member, new BuildPlan(nested)));
                }
            }

            return plans.Count == 0 ? null : new ObjectPlan(type, constructor, [], [.. plans], []);
        }

        /// <summary>A value configured for one of the names, else the source's own.</summary>
        private SourceValue? Lookup(IEnumerable<string> names, Type target)
        {
            foreach (string name in names)
            {
                if (options.Values.TryGetValue(name, out Delegate? function))
                {
                    options.Expressions.TryGetValue(name, out System.Linq.Expressions.LambdaExpression? expression);
                    options.Contexts.TryGetValue(name, out Type? context);
                    return new ConfiguredValue(function, expression, $"{target.Name}.{name}", context);
                }
            }

            return source.Find(names);
        }

        /// <summary>
        /// As <see cref="Read"/>, for a member or constructor parameter: a collection is also given
        /// a collection of its own and an empty one for null, where the pair says so. A value
        /// configured with <c>Set</c> is the caller's own and is left as it is.
        /// </summary>
        private ReadPlan ReadMember(SourceValue value, Type to, string description, Type target)
        {
            ReadPlan plan = Read(value, to, description, target);

            if ((!options.CopyCollections && !options.EmptyCollectionsForNull) || value is ConfiguredValue || plan.Boxed)
            {
                return plan;
            }

            Type from = plan.Value.Type;
            bool copy = options.CopyCollections && plan.Conversion.Kind == ConversionKind.Assignable;
            bool collection = plan.Conversion.Kind is ConversionKind.Assignable or ConversionKind.Collection;

            if (!collection || !CollectionCopies.IsCollection(from) || !CollectionCopies.IsCollection(to))
            {
                return plan;
            }

            if (copy)
            {
                MethodInfo method = CollectionCopies.Copy(from, to)
                    ?? throw new InvalidOperationException(
                        $"{description} cannot be copied by CopyCollections: the engine builds no collection of that type. "
                        + "Give it a value with Set, or leave it alone with Ignore.");

                plan = plan with { Conversion = new ValueConversion(ConversionKind.Copy, method) };
            }

            // A struct holds no null.
            if (options.EmptyCollectionsForNull && !from.IsValueType)
            {
                MethodInfo empty = CollectionCopies.Empty(to)
                    ?? throw new InvalidOperationException(
                        $"{description} cannot be made empty for null by EmptyCollectionsForNull: the engine builds no collection of that type. "
                        + "Give it a value with Set, or leave it alone with Ignore.");

                plan = plan with { EmptyForNull = empty };
            }

            return plan;
        }

        public ReadPlan Read(SourceValue value, Type to, string description, Type target)
        {
            value = value.As(Nullable.GetUnderlyingType(to) ?? to);

            // Where the member can hold a null, a null item is no value; where it cannot, it is read as any other.
            if (!to.IsValueType || Nullable.GetUnderlyingType(to) != null)
            {
                value = value.NullIsMissing();
            }

            if (to == typeof(object) && value.HasBoxedForm)
            {
                return new ReadPlan(value, to, description, Boxed: true, new ValueConversion(ConversionKind.Assignable));
            }

            if (ValueConversion.IsAssignable(value.Type, to))
            {
                return new ReadPlan(value, to, description, Boxed: false, new ValueConversion(ConversionKind.Assignable));
            }

            Type from = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
            Type core = Nullable.GetUnderlyingType(to) ?? to;
            ValueConversion conversion = ValueConversion.Find(from, core);

            if (conversion.Kind == ConversionKind.Runtime)
            {
                return new ReadPlan(value, to, description, Boxed: false, ValueConversion.AtRunTime(to));
            }

            if (conversion.Kind != ConversionKind.None)
            {
                return new ReadPlan(value, to, description, Boxed: false, conversion);
            }

            if (value.HasBoxedForm)
            {
                // No conversion known for the type the source reports: decide per value at run time.
                return new ReadPlan(value, to, description, Boxed: true, ValueConversion.AtRunTime(to));
            }

            throw new InvalidOperationException(
                $"{target.Name} cannot be built from {source.Description}: {description} has no usable source. "
                + $"There is no mapping from {from.Name} to {core.Name}.");
        }
    }
}
