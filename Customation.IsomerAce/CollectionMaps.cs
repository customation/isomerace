using System.Reflection;
using System.Runtime.InteropServices;

namespace Customation.IsomerAce;

/// <summary>
/// Maps a collection element by element: for collection members inside
/// compiled mappers, and for a sequence given to <c>MapAll</c>.
/// </summary>
internal static class CollectionMaps
{
    private static readonly Type[] ListTargets =
    [
        typeof(List<>), typeof(IEnumerable<>), typeof(ICollection<>), typeof(IList<>),
        typeof(IReadOnlyCollection<>), typeof(IReadOnlyList<>),
    ];

    private static readonly Type[] SetTargets = [typeof(HashSet<>), typeof(ISet<>), typeof(IReadOnlySet<>)];

    private static readonly Type[] DictionaryTargets =
        [typeof(Dictionary<,>), typeof(IDictionary<,>), typeof(IReadOnlyDictionary<,>)];

    /// <summary>
    /// The method that maps a <paramref name="from"/> collection to a
    /// <paramref name="to"/> collection, or null when they are not such a pair.
    /// Targets: arrays, <see cref="List{T}"/>, <see cref="HashSet{T}"/> and
    /// <see cref="Dictionary{TKey, TValue}"/>, and the interfaces those implement.
    /// A <paramref name="from"/> with a registered source is one item, not a collection.
    /// </summary>
    public static MethodInfo? Find(Type from, Type to)
    {
        if (MapSources.IsRegistered(from) || ElementType(from) is not Type fromElement)
        {
            return null;
        }

        if (to.IsGenericType && Array.IndexOf(DictionaryTargets, to.GetGenericTypeDefinition()) >= 0)
        {
            return fromElement.IsGenericType && fromElement.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
                ? typeof(CollectionMaps).GetMethod(nameof(ToDictionary))!
                    .MakeGenericMethod([.. fromElement.GenericTypeArguments, .. to.GenericTypeArguments])
                : null;
        }

        return Describe(from, to) is { } pair
            ? typeof(CollectionMaps).GetMethod(pair.Method)!.MakeGenericMethod(fromElement, pair.ToElement)
            : null;
    }

    /// <summary>
    /// For a pair of an enumerable and an array, list or set: the name of the
    /// method that builds the target (ToArray, ToList, ToHashSet; the same
    /// names exist on <see cref="Enumerable"/>) and the two element types.
    /// </summary>
    public static (string Method, Type FromElement, Type ToElement)? Describe(Type from, Type to)
    {
        if (MapSources.IsRegistered(from) || ElementType(from) is not Type fromElement)
        {
            return null;
        }

        if (to.IsArray && to.GetArrayRank() == 1)
        {
            return (nameof(ToArray), fromElement, to.GetElementType()!);
        }

        if (!to.IsGenericType)
        {
            return null;
        }

        Type definition = to.GetGenericTypeDefinition();
        string? method = Array.IndexOf(ListTargets, definition) >= 0 ? nameof(ToList)
            : Array.IndexOf(SetTargets, definition) >= 0 ? nameof(ToHashSet)
            : null;

        return method == null ? null : (method, fromElement, to.GenericTypeArguments[0]);
    }

    /// <summary>The <c>T</c> of the <see cref="IEnumerable{T}"/> a type is; null for a string or a non-collection.</summary>
    public static Type? ElementType(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        if (type.IsArray)
        {
            return type.GetElementType();
        }

        foreach (Type implemented in type.IsInterface ? [type, .. type.GetInterfaces()] : type.GetInterfaces())
        {
            if (implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                return implemented.GenericTypeArguments[0];
            }
        }

        return null;
    }

    /// <summary>
    /// For a collection member. Elements of the target's own element type
    /// are taken as they are, like any member value of the same type.
    /// </summary>
    public static List<TTo> ToList<TFrom, TTo>(IEnumerable<TFrom> source)
        => typeof(TFrom) == typeof(TTo) ? new List<TTo>((IEnumerable<TTo>)source) : MapEach<TFrom, TTo>(source);

    /// <summary>
    /// For a sequence given to <c>MapAll</c>. Where the target collects from
    /// these sources they are folded: sources with the same key give one
    /// target. Otherwise every element is mapped on its own.
    /// </summary>
    public static List<TTo> MapMany<TFrom, TTo>(IEnumerable<TFrom> source)
    {
        if (Mapper<TFrom, TTo>.Folding is { } fold)
        {
            return Folded(source, fold);
        }

        if (KeyedFolds<TFrom, TTo>.Possible)
        {
            // Dictionaries say what they hold only when looked at: the first one speaks for all.
            ICollection<TFrom> items = source as ICollection<TFrom> ?? [.. source];

            foreach (TFrom item in items)
            {
                if (item is not null)
                {
                    return KeyedFolds<TFrom, TTo>.For(item) is { } keyed ? Folded(items, keyed) : MapEach<TFrom, TTo>(items);
                }
            }

            return MapEach<TFrom, TTo>(items);
        }

        return MapEach<TFrom, TTo>(source);
    }

    /// <summary>Every item through the fold's step: one object per key, in the order the keys first came.</summary>
    public static List<TTo> Folded<TFrom, TTo>(IEnumerable<TFrom> source, CompiledFold<TFrom, TTo> fold)
    {
        object[] state = fold.Begin();
        Action<TFrom, object[]> step = fold.Step;

        foreach (TFrom item in source)
        {
            step(item, state);
        }

        return CompiledFold<TFrom, TTo>.Results(state);
    }

    /// <summary>
    /// Every element through the pair's method, as <c>Map</c> would map it. For a class mapped to itself
    /// that is a new object per element.
    /// </summary>
    public static List<TTo> MapEach<TFrom, TTo>(IEnumerable<TFrom> source)
    {
        if (typeof(TFrom) == typeof(TTo) && IsAssigned(typeof(TTo)))
        {
            return new List<TTo>((IEnumerable<TTo>)source);
        }

        if (!Mapper<TFrom, TTo>.Options.PreserveReferences)
        {
            return Each<TFrom, TTo>(source);
        }

        // One call remembers what it made across all its elements, not per element.
        MapContext.Enter();
        try
        {
            return Each<TFrom, TTo>(source);
        }
        finally
        {
            MapContext.Exit();
        }
    }

    /// <summary>
    /// Whether mapping a <paramref name="type"/> to itself is an assignment:
    /// a single value, a struct, a collection, or <see cref="object"/>, whose
    /// elements are each mapped as what they are.
    /// </summary>
    private static bool IsAssigned(Type type)
        => type == typeof(object) || type.IsValueType || !SourceBinding.IsObject(type);

    private static List<TTo> Each<TFrom, TTo>(IEnumerable<TFrom> source)
        => Each(source, Mapper<TFrom, TTo>.Compiled);

    /// <summary>Every element through <paramref name="map"/>, in order.</summary>
    public static List<TTo> Each<TFrom, TTo>(IEnumerable<TFrom> source, Func<TFrom, TTo> map)
    {
        if (source is List<TFrom> list)
        {
            List<TTo> mapped = new(list.Count);
            foreach (TFrom item in CollectionsMarshal.AsSpan(list))
            {
                mapped.Add(map(item));
            }

            return mapped;
        }

        if (source is TFrom[] array)
        {
            List<TTo> mapped = new(array.Length);
            foreach (TFrom item in array)
            {
                mapped.Add(map(item));
            }

            return mapped;
        }

        List<TTo> result = source.TryGetNonEnumeratedCount(out int count) ? new(count) : [];
        foreach (TFrom item in source)
        {
            result.Add(map(item));
        }

        return result;
    }

    public static TTo[] ToArray<TFrom, TTo>(IEnumerable<TFrom> source)
    {
        if (typeof(TFrom) == typeof(TTo))
        {
            return [.. (IEnumerable<TTo>)source];
        }

        return ArrayOf(source, Mapper<TFrom, TTo>.Compiled);
    }

    /// <summary>
    /// As <see cref="ToArray{TFrom, TTo}"/>, through the method given and not the
    /// pair's own: for a source that is not registered. Null gives null.
    /// </summary>
    public static TTo[]? MapToArray<TFrom, TTo>(IEnumerable<TFrom>? source, Func<TFrom, TTo> map)
        => source == null ? null : ArrayOf(source, map);

    private static TTo[] ArrayOf<TFrom, TTo>(IEnumerable<TFrom> source, Func<TFrom, TTo> map)
    {
        ReadOnlySpan<TFrom> items = source switch
        {
            TFrom[] array => array,
            List<TFrom> list => CollectionsMarshal.AsSpan(list),
            _ => [.. source],
        };

        TTo[] result = new TTo[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            result[i] = map(items[i]);
        }

        return result;
    }

    public static HashSet<TTo> ToHashSet<TFrom, TTo>(IEnumerable<TFrom> source)
    {
        if (typeof(TFrom) == typeof(TTo))
        {
            return new HashSet<TTo>((IEnumerable<TTo>)source);
        }

        return SetOf(source, Mapper<TFrom, TTo>.Compiled);
    }

    /// <summary>
    /// As <see cref="ToHashSet{TFrom, TTo}"/>, through the method given and not the
    /// pair's own: for a source that is not registered. Null gives null.
    /// </summary>
    public static HashSet<TTo>? MapToHashSet<TFrom, TTo>(IEnumerable<TFrom>? source, Func<TFrom, TTo> map)
        => source == null ? null : SetOf(source, map);

    private static HashSet<TTo> SetOf<TFrom, TTo>(IEnumerable<TFrom> source, Func<TFrom, TTo> map)
    {
        HashSet<TTo> result = [];
        foreach (TFrom item in source)
        {
            result.Add(map(item));
        }

        return result;
    }

    /// <summary>
    /// As <see cref="ToList{TFrom, TTo}"/>, through the method given and not the
    /// pair's own: for a source that is not registered. Null gives null.
    /// </summary>
    public static List<TTo>? MapToList<TFrom, TTo>(IEnumerable<TFrom>? source, Func<TFrom, TTo> map)
        => source == null ? null : Each(source, map);

    /// <summary>Keys and values are mapped one by one. The target uses the default comparer for its keys.</summary>
    public static Dictionary<TToKey, TToValue> ToDictionary<TFromKey, TFromValue, TToKey, TToValue>(
        IEnumerable<KeyValuePair<TFromKey, TFromValue>> source)
        where TToKey : notnull
    {
        Func<TFromKey, TToKey> mapKey = Mapper<TFromKey, TToKey>.Compiled;
        Func<TFromValue, TToValue> mapValue = Mapper<TFromValue, TToValue>.Compiled;
        Dictionary<TToKey, TToValue> result = source.TryGetNonEnumeratedCount(out int count) ? new(count) : [];

        foreach (KeyValuePair<TFromKey, TFromValue> pair in source)
        {
            result[mapKey(pair.Key)] = mapValue(pair.Value);
        }

        return result;
    }
}
