using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace IsomerAce;

/// <summary>Picks the source for a mapper's source type.</summary>
internal static class MapSources
{
    private static readonly Lock Gate = new();
    private static volatile Dictionary<Type, Func<MapSource>> _registered = [];

    /// <summary>
    /// Makes <paramref name="make"/> the way a source of exactly <paramref name="type"/>
    /// is read from now on. A later registration replaces an earlier one.
    /// </summary>
    public static void Register(Type type, Func<MapSource> make)
    {
        lock (Gate)
        {
            Dictionary<Type, Func<MapSource>> added = new(_registered) { [type] = make };
            _registered = added;
        }
    }

    /// <summary>
    /// Whether a source was registered for exactly <paramref name="type"/>. Such
    /// a type is one item read through its source, whatever else it is: also
    /// when it is a sequence, a dictionary or a kind of source of its own.
    /// </summary>
    public static bool IsRegistered(Type type) => Registered(type) != null;

    /// <summary>The source that reads from a <paramref name="type"/>: the one registered for it, else the most specific one there is.</summary>
    public static MapSource For(Type type)
        => Registered(type) is { } make ? make()
        : DictionarySource.Lookup(type) is MethodInfo tryGetValue ? new DictionarySource(type, tryGetValue)
        : new ObjectSource(type);

    /// <summary>
    /// The way a source of exactly <paramref name="type"/> is made, if one is
    /// registered. Where none is and the type is a <c>JsonElement</c>, the one
    /// place the engine knows of JSON: the library's own JSON source is
    /// registered first, so that a JSON element is read as JSON without anyone
    /// asking for it. A source registered by the caller, before or after, wins.
    /// </summary>
    private static Func<MapSource>? Registered(Type type)
    {
        if (_registered.TryGetValue(type, out Func<MapSource>? make))
        {
            return make;
        }

        // Compared by name, so that System.Text.Json is not loaded by an application that does not use it.
        if (type.IsValueType && type.Name == "JsonElement" && type.FullName == "System.Text.Json.JsonElement")
        {
            RegisterJson();
            return _registered.GetValueOrDefault(type);
        }

        return null;
    }

    /// <summary>Registers the JSON source for <c>JsonElement</c> unless a source is registered for it by now. Not inlined: it is the only code that touches the JSON types.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterJson()
    {
        Json.JsonSource source = Json.JsonSource.Default;

        lock (Gate)
        {
            if (!_registered.ContainsKey(typeof(System.Text.Json.JsonElement)))
            {
                _registered = new(_registered) { [typeof(System.Text.Json.JsonElement)] = () => source.Begin(new CompileScope()) };
            }
        }
    }

    /// <summary>
    /// The source for dictionaries that all hold <paramref name="keys"/>: a
    /// table whose columns are known, where a dictionary on its own has
    /// whatever keys it turns out to have. Null for a type that is no dictionary.
    /// </summary>
    public static MapSource? ForKeys(Type type, string[] keys)
        => DictionarySource.Lookup(type) is MethodInfo tryGetValue ? new DictionarySource(type, tryGetValue, keys) : null;

    /// <summary>
    /// The source for one dictionary on its own that holds <paramref name="keys"/>, which are those an object can be
    /// built from: a member is asked for as in <see cref="For"/>, by the dictionary itself, and an object that has no
    /// key of its own is built from the keys with its name in front.
    /// </summary>
    /// <param name="type">The dictionary's type.</param>
    /// <param name="keys">The keys.</param>
    /// <param name="own">The names the dictionary has a value for, by its own comparer, each with the key it has it under.</param>
    public static MapSource ForOne(Type type, string[] keys, (string Name, string Key)[] own)
        => new DictionarySource(type, DictionarySource.Lookup(type)!, keys, own);
}

/// <summary>
/// A source that is an object: its values are its readable members, and
/// members of its members under a flattened name (<c>CustomerName</c> is
/// <c>Customer.Name</c>). A null object on the way to a member is a missing value.
/// </summary>
internal sealed class ObjectSource(Type type) : MapSource
{
    public override string Description => $"the members of {type.Name}";

    public override SourceValue? Find(IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            if (SourceBinding.Find(type, name) is SourcePath path)
            {
                return new MemberValue(type, path);
            }
        }

        return null;
    }

    /// <summary>Anything but two objects is one conversion of the whole source: a list, a number.</summary>
    /// <remarks>A struct onto its own type is such a conversion too: assigning it copies it.</remarks>
    public override bool IsSingle(Type target)
        => (target == type && type.IsValueType) || !ValueConversion.IsObjectPair(type, target);

    public override SourceValue Single(Type target) => new SelfValue(type);

    private IReadOnlyList<(string Name, SourceValue Value)>? _named;

    /// <summary>The readable members, in the order the type declares them, each as one value.</summary>
    public override IReadOnlyList<(string Name, SourceValue Value)> Named
        => _named ??= [.. SourceBinding.Readable(type).Select(member => (member.Name, (SourceValue)new MemberValue(type, new SourcePath([member], SourceBinding.TypeOf(member)))))];

    /// <summary>
    /// The members of a member that is an object, as values read through it:
    /// a null object on the way makes each of them a missing value.
    /// </summary>
    public override IReadOnlyList<(string Name, SourceValue Value)>? Inside(SourceValue value)
    {
        if (value is not MemberValue { Members: var path } member)
        {
            return null;
        }

        // A struct that may be missing is an object whose values are missing when it is.
        Type objectType = Nullable.GetUnderlyingType(member.Type) ?? member.Type;

        if (!SourceBinding.IsObject(objectType) && !TextTypes.HasParts(objectType))
        {
            return null;
        }

        return [.. SourceBinding.Readable(objectType).Select(inner
            => (inner.Name, (SourceValue)new MemberValue(type, new SourcePath([.. path, inner], SourceBinding.TypeOf(inner)))))];
    }

    public override bool CanBeNull => true;

    public override bool AssignsDefaultWhenMissing => true;

    /// <summary>
    /// A list of flat objects is what a join gives: one item per child, the
    /// parent's values repeated.
    /// </summary>
    public override bool Folds => true;

    /// <summary>One member, or a chain of them, of the source object.</summary>
    private sealed class MemberValue(Type sourceType, SourcePath path) : SourceValue
    {
        // Two finds of one member give two of these; they are the same value.
        public override bool Equals(object? obj)
            => obj is MemberValue other && path.Members.AsSpan().SequenceEqual(other.Members);

        public override int GetHashCode() => path.Members[^1].Name.GetHashCode(StringComparison.Ordinal);

        public MemberInfo[] Members => path.Members;

        public override MemberInfo? Member => path.Members[^1];

        /// <summary>The object the last member is read from, when it is not the source itself.</summary>
        private LocalBuilder? _owner;

        public override Type Type => path.Type;

        public override string Description => $"{sourceType.Name}.{string.Join(".", path.Members.Select(member => member.Name))}";

        public override bool CanBeNull => !path.Type.IsValueType || Nullable.GetUnderlyingType(path.Type) != null;

        public override bool HasProbe => path.Members.Length > 1;

        /// <summary>Walks to the object that holds the last member; any null on the way is a missing value.</summary>
        public override void EmitProbe(EmitContext context, Label skip)
        {
            if (path.Members.Length == 1)
            {
                return;
            }

            ILGenerator il = context.IL;
            Type owner = sourceType;
            il.Emit(OpCodes.Ldarg_1);

            for (int i = 0; i < path.Members.Length - 1; i++)
            {
                EmitGet(il, path.Members[i], owner);
                owner = SourceBinding.TypeOf(path.Members[i]);

                if (Nullable.GetUnderlyingType(owner) is { } underlying)
                {
                    // A nullable without a value on the way is a missing value; with one, its value is the owner.
                    LocalBuilder nullable = il.DeclareLocal(owner);
                    il.Emit(OpCodes.Stloc, nullable);
                    il.Emit(OpCodes.Ldloca, nullable);
                    il.Emit(OpCodes.Call, owner.GetProperty(nameof(Nullable<int>.HasValue))!.GetMethod!);
                    il.Emit(OpCodes.Brfalse, skip);
                    il.Emit(OpCodes.Ldloca, nullable);
                    il.Emit(OpCodes.Call, owner.GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!);
                    owner = underlying;
                }
                else if (!owner.IsValueType)
                {
                    LocalBuilder reference = il.DeclareLocal(owner);
                    il.Emit(OpCodes.Stloc, reference);
                    il.Emit(OpCodes.Ldloc, reference);
                    il.Emit(OpCodes.Brfalse, skip);
                    il.Emit(OpCodes.Ldloc, reference);
                }
            }

            _owner = il.DeclareLocal(owner);
            il.Emit(OpCodes.Stloc, _owner);
        }

        public override void EmitLoad(EmitContext context)
        {
            ILGenerator il = context.IL;

            if (_owner == null)
            {
                il.Emit(OpCodes.Ldarg_1);
                EmitGet(il, path.Members[^1], sourceType);
            }
            else
            {
                il.Emit(OpCodes.Ldloc, _owner);
                EmitGet(il, path.Members[^1], _owner.LocalType);
            }
        }

        public override Expression ToExpression(Expression source)
            => path.Members.Aggregate(
                source,
                (owner, member) => Expression.MakeMemberAccess(
                    Nullable.GetUnderlyingType(owner.Type) != null ? Expression.Property(owner, nameof(Nullable<int>.Value)) : owner, member));

        /// <summary>Replaces the object on the stack with the value of one of its members.</summary>
        private static void EmitGet(ILGenerator il, MemberInfo member, Type owner)
        {
            if (member is FieldInfo field)
            {
                il.Emit(OpCodes.Ldfld, field);
            }
            else if (owner.IsValueType)
            {
                LocalBuilder value = il.DeclareLocal(owner);
                il.Emit(OpCodes.Stloc, value);
                il.Emit(OpCodes.Ldloca, value);
                il.Emit(OpCodes.Call, ((PropertyInfo)member).GetMethod!);
            }
            else
            {
                il.Emit(OpCodes.Callvirt, ((PropertyInfo)member).GetMethod!);
            }
        }
    }
}

/// <summary>A value that is looked for under names when the mapper runs.</summary>
internal interface INamedValue
{
    /// <summary>The names, best first.</summary>
    string[] Names { get; }
}

/// <summary>The source argument itself, for targets made by one conversion of it.</summary>
internal sealed class SelfValue(Type type) : SourceValue
{
    public override Type Type => type;

    public override string Description => type.Name;

    public override bool CanBeNull => !type.IsValueType || Nullable.GetUnderlyingType(type) != null;

    public override void EmitLoad(EmitContext context) => context.IL.Emit(OpCodes.Ldarg_1);

    public override Expression ToExpression(Expression source) => source;
}

/// <summary>
/// A source that is a dictionary with string keys: its values are whatever
/// its keys hold when the mapper runs. A key that is not there, or holds
/// null, is a missing value, and leaves the member as the constructor made it.
/// </summary>
/// <remarks>
/// Which keys exist is not known when the mapper is generated, so every name
/// is taken to have a value, and a member's names are tried in turn at run
/// time. Whether keys match in any case is up to the dictionary's own
/// comparer. A value is converted by the class it turns out to have; a
/// dictionary found as a value becomes the object the member asks for.
/// </remarks>
/// <param name="type">The dictionary's type.</param>
/// <param name="tryGetValue">Its <c>TryGetValue(string, out TValue)</c>, from <see cref="Lookup"/>.</param>
/// <param name="known">
/// The keys every dictionary is taken to hold, when many of one shape are
/// mapped together; null when nothing is known until a dictionary is read.
/// </param>
/// <param name="own">
/// Not null where <paramref name="known"/> are keys of one dictionary on its own, which hold what objects can be built
/// from: a member is then asked for at run time all the same. The names that dictionary has a value for, each with the
/// key it has it under, which its comparer may take for the name although it is written otherwise.
/// </param>
internal sealed class DictionarySource(Type type, MethodInfo tryGetValue, string[]? known = null, (string Name, string Key)[]? own = null) : MapSource
{
    /// <summary>What a key of <see cref="_parts"/> adds to <see cref="_found"/>, besides the one that every key adds.</summary>
    private const long Part = 1L << 32;

    /// <summary>How many keys have been found so far, and in the upper half how many of <see cref="_parts"/>; null where nothing asks.</summary>
    private LocalBuilder? _found;

    /// <summary>The values that stand for an object that could be built from other keys.</summary>
    private SourceValue[] _parts = [];

    private readonly MethodInfo _tryGetValue = tryGetValue;
    private readonly Type _valueType = tryGetValue.GetParameters()[1].ParameterType.GetElementType()!;

    /// <summary>
    /// The <c>TryGetValue</c> to read a <paramref name="type"/> with, or null
    /// when it is not a dictionary with string keys. The class's own method
    /// when it has one, which is called directly; else the interface's.
    /// </summary>
    public static MethodInfo? Lookup(Type type)
    {
        foreach (Type candidate in type.GetInterfaces().Prepend(type))
        {
            if (candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() is Type definition
                && (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
                && candidate.GenericTypeArguments[0] == typeof(string))
            {
                Type[] signature = [typeof(string), candidate.GenericTypeArguments[1].MakeByRefType()];
                return (type.IsInterface ? null : type.GetMethod("TryGetValue", signature)) ?? candidate.GetMethod("TryGetValue", signature);
            }
        }

        return null;
    }

    public override string Description => $"the keys of {type.Name}";

    private IReadOnlyList<(string Name, SourceValue Value)>? _named;

    /// <summary>The known keys, in the order they were given; null when they are only known when a dictionary is read.</summary>
    public override IReadOnlyList<(string Name, SourceValue Value)>? Named
        => known == null ? null : _named ??= [.. known.Select(key => (key, (SourceValue)new KeyValue(this, [key], key)))];

    /// <summary>
    /// With unknown keys every name is a candidate, tried when a dictionary
    /// is read. With known keys a name is found or it is not: exactly
    /// (ignoring case) first, then ignoring underscores, as for columns.
    /// </summary>
    public override SourceValue? Find(IEnumerable<string> names)
    {
        if (known == null)
        {
            return new KeyValue(this, [.. names]);
        }

        if (own != null)
        {
            string[] asked = [.. names];
            return new KeyValue(this, asked, asked.Select(name => Array.Find(own, value => value.Name == name).Key).FirstOrDefault(key => key != null));
        }

        return FindInside(names);
    }

    /// <summary>The known key a name refers to: exactly (ignoring case) first, then ignoring underscores.</summary>
    public override SourceValue? FindInside(IEnumerable<string> names)
    {
        if (known == null)
        {
            return Find(names);
        }

        // The key as written first, as one dictionary on its own would be asked for it.
        foreach (StringComparison comparison in (ReadOnlySpan<StringComparison>)[StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase])
        {
            foreach (string name in names)
            {
                if (Array.Find(known, key => string.Equals(key, name, comparison)) is string key)
                {
                    return new KeyValue(this, [key], key);
                }
            }
        }

        foreach (string name in names)
        {
            string loose = SourceBinding.Loose(name);
            if (Array.Find(known, key => string.Equals(SourceBinding.Loose(key), loose, StringComparison.OrdinalIgnoreCase)) is string key)
            {
                return new KeyValue(this, [key], key);
            }
        }

        return null;
    }

    /// <summary>Only an object is filled key by key; anything else is one conversion of the whole dictionary.</summary>
    /// <remarks>But a type that is its text, or a number, is made from the known keys as from the columns of a row.</remarks>
    public override bool IsSingle(Type target)
        => (!SourceBinding.IsObject(target) && !TextTypes.HasParts(target)) || (IsRow(target) && IsOneValue(target, () => ValueConversion.IsKnown(_valueType, target)));

    public override SourceValue Single(Type target) => SourceBinding.IsObject(target) ? First! : new SelfValue(type);

    private bool IsRow(Type target) => known is { Length: > 0 } && own == null && TextTypes.IsKnown(target);

    /// <summary>The value of the first of the known keys.</summary>
    public override SourceValue? First => Named is [{ } first, ..] ? first.Value : null;

    /// <summary>
    /// With unknown keys every name would seem to have a value, so nothing
    /// can be told from prefixes: <see cref="PrefixedKeys{TSource, TTarget}"/>
    /// looks at the keys of one that has more than was asked for. With known keys it can.
    /// </summary>
    public override bool HasPrefixedValues => known != null;

    public override bool Folds => known != null && own == null;

    /// <summary>Whether the known keys are those of one dictionary on its own.</summary>
    public bool IsAlone => own != null;

    /// <summary>What an object is built from is taken once, as the column of a row is.</summary>
    public override bool ReadsInOrder => own != null;

    public override bool Lacks(SourceValue value) => own != null && value is KeyValue { Key: null };

    public override bool CanBeNull => true;

    /// <summary>Counts the keys that are found from here on, in the method that is emitted.</summary>
    /// <param name="context">The method.</param>
    /// <param name="parts">The values that leave nothing to look for in other keys once each of them has its key; none where no values do.</param>
    public void EmitCountFound(EmitContext context, SourceValue[] parts)
    {
        _found = context.IL.DeclareLocal(typeof(long));
        _parts = parts;
    }

    /// <summary>Branches to <paramref name="all"/> when every key of the dictionary (argument 1) has been found, or no other key is of use.</summary>
    public void EmitIfAllFound(EmitContext context, Label all)
    {
        ILGenerator il = context.IL;

        if (_parts.Length > 0)
        {
            il.Emit(OpCodes.Ldloc, _found!);
            il.Emit(OpCodes.Ldc_I8, _parts.Length * Part);
            il.Emit(OpCodes.Bge, all);
        }

        il.Emit(OpCodes.Ldarg_1);
        EmitCount(il);
        il.Emit(OpCodes.Ldloc, _found!);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Beq, all);
    }

    /// <summary>With the dictionary on the stack: how many keys it has, read directly from the framework's own class; -1 for one of another class that does not say.</summary>
    private void EmitCount(ILGenerator il)
    {
        if (type == typeof(Dictionary<,>).MakeGenericType(typeof(string), _valueType))
        {
            il.Emit(OpCodes.Callvirt, type.GetProperty(nameof(ICollection<int>.Count))!.GetMethod!);
            return;
        }

        // Every dictionary interface is one of the two.
        Type counted = type.GetInterfaces().Prepend(type)
            .First(candidate => candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() is Type definition
                && (definition == typeof(ICollection<>) || definition == typeof(IReadOnlyCollection<>))
                && candidate.GenericTypeArguments[0] is { IsGenericType: true } entry
                && entry.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
                && entry.GenericTypeArguments[0] == typeof(string));

        il.Emit(OpCodes.Call, typeof(DictionarySource)
            .GetMethod(counted.GetGenericTypeDefinition() == typeof(ICollection<>) ? nameof(CountOf) : nameof(ReadOnlyCountOf))!
            .MakeGenericMethod(counted.GenericTypeArguments));
    }

    /// <summary>How many entries a dictionary has; -1 for one that does not say.</summary>
    public static int CountOf<TEntry>(ICollection<TEntry> dictionary)
    {
        try
        {
            return dictionary.Count;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    /// <summary>As <see cref="CountOf"/>, for a dictionary that is only read.</summary>
    public static int ReadOnlyCountOf<TEntry>(IReadOnlyCollection<TEntry> dictionary)
    {
        try
        {
            return dictionary.Count;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private sealed class KeyValue(DictionarySource source, string[] names, string? key = null) : SourceValue, INamedValue
    {
        // Two finds of one key give two of these; they are the same value.
        public override bool Equals(object? obj)
            => obj is KeyValue other && ReferenceEquals(source, other.Source)
                && (key != null ? key == other.Key : other.Key == null && names.AsSpan().SequenceEqual(other.Names));

        public override int GetHashCode() => (key ?? names[0]).GetHashCode(StringComparison.Ordinal);

        /// <summary>The key the value is known to have; null for none.</summary>
        public string? Key => key;

        private DictionarySource Source => source;

        public string[] Names => names;

        private LocalBuilder _value = null!;

        public override Type Type => source._valueType;

        public override string Description => $"Key '{names[0]}'";

        /// <summary>A reference is checked by the probe; a nullable value is left to the conversion.</summary>
        public override bool CanBeNull => Nullable.GetUnderlyingType(Type) != null;

        public override bool HasProbe => true;

        public override void EmitProbe(EmitContext context, Label skip)
        {
            ILGenerator il = context.IL;
            Label found = il.DefineLabel();
            _value = il.DeclareLocal(Type);

            foreach (string name in names.Distinct(StringComparer.Ordinal))
            {
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldstr, name);
                il.Emit(OpCodes.Ldloca, _value);
                il.Emit(source._tryGetValue.DeclaringType!.IsValueType ? OpCodes.Call : OpCodes.Callvirt, source._tryGetValue);
                il.Emit(OpCodes.Brtrue, found);
            }

            il.Emit(OpCodes.Br, skip);
            il.MarkLabel(found);

            if (source._found is { } count)
            {
                il.Emit(OpCodes.Ldloc, count);
                il.Emit(OpCodes.Ldc_I8, source._parts.Contains(this) ? Part + 1 : 1);
                il.Emit(OpCodes.Add);
                il.Emit(OpCodes.Stloc, count);
            }

            if (!Type.IsValueType)
            {
                il.Emit(OpCodes.Ldloc, _value);
                il.Emit(OpCodes.Brfalse, skip);
            }
        }

        public override void EmitLoad(EmitContext context) => context.IL.Emit(OpCodes.Ldloc, _value);

        /// <summary>
        /// Every member seems to have a key, also those the values can never
        /// be converted to. Such a member is not an error when the mapper is
        /// generated: it fails only if its key does turn up.
        /// </summary>
        public override bool HasBoxedForm => true;

        public override void EmitLoadBoxed(EmitContext context)
        {
            context.IL.Emit(OpCodes.Ldloc, _value);

            if (Type.IsValueType)
            {
                context.IL.Emit(OpCodes.Box, Type);
            }
        }
    }
}
