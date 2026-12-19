using System.Collections;
using System.Reflection;

namespace IsomerAce;

/// <summary>
/// Collections of their own: for a pair that says a collection that would be
/// passed on as it is is copied (<see cref="MapConfiguration{TSource, TTarget}.CopyCollections"/>),
/// and one that is null becomes empty (<see cref="MapConfiguration{TSource, TTarget}.EmptyCollectionsForNull"/>).
/// The kinds are the ones <see cref="CollectionMaps"/> builds: arrays, lists, sets and
/// dictionaries, and the interfaces of them. The elements are passed on as they are.
/// </summary>
internal static class CollectionCopies
{
    /// <summary>
    /// Whether <paramref name="type"/> is a collection here: an array or something enumerable
    /// that is not a single value. A <see cref="string"/> and a <c>byte[]</c> are single
    /// values, as <see cref="TargetBinding.IsScalar"/> has them, and so is a type with a conversion of its own
    /// or a source registered for it.
    /// </summary>
    public static bool IsCollection(Type type)
        => type != typeof(byte[])
            && (type.IsArray
                || (typeof(IEnumerable).IsAssignableFrom(type)
                    && !TargetBinding.IsScalar(type)
                    && !MapSources.IsRegistered(type)));

    /// <summary>
    /// The static method that makes a new <paramref name="to"/> with the elements of a
    /// <paramref name="from"/>, which is one already; it takes a null and gives null. Null when the
    /// engine builds no collection of the type <paramref name="to"/>.
    /// </summary>
    public static MethodInfo? Copy(Type from, Type to)
    {
        if (to.IsArray)
        {
            return to.GetArrayRank() == 1 ? Method(nameof(CopyArray), [from, to.GetElementType()!]) : null;
        }

        if (!to.IsGenericType)
        {
            return null;
        }

        Type definition = to.GetGenericTypeDefinition();
        Type[] arguments = to.GenericTypeArguments;

        if (Array.IndexOf(CollectionMaps.ListTargets, definition) >= 0)
        {
            return Method(nameof(CopyList), [from, arguments[0], to]);
        }

        if (Array.IndexOf(CollectionMaps.SetTargets, definition) >= 0)
        {
            return Method(nameof(CopySet), [from, arguments[0], to]);
        }

        if (Array.IndexOf(CollectionMaps.DictionaryTargets, definition) >= 0
            && CollectionMaps.ElementType(from) is { IsGenericType: true } entry
            && entry.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
            && entry.GenericTypeArguments[0] == arguments[0]
            && entry.GenericTypeArguments[1] == arguments[1])
        {
            return Method(nameof(CopyDictionary), [from, arguments[0], arguments[1], to]);
        }

        return null;
    }

    /// <summary>
    /// The static method with no parameters that makes an empty <paramref name="to"/>, or null
    /// when the engine builds no collection of that type.
    /// </summary>
    public static MethodInfo? Empty(Type to)
    {
        if (to.IsArray)
        {
            return to.GetArrayRank() == 1 ? Method(nameof(EmptyArray), [to.GetElementType()!]) : null;
        }

        if (!to.IsGenericType)
        {
            return null;
        }

        Type definition = to.GetGenericTypeDefinition();
        Type[] arguments = to.GenericTypeArguments;

        if (Array.IndexOf(CollectionMaps.ListTargets, definition) >= 0)
        {
            return Method(nameof(EmptyList), [arguments[0], to]);
        }

        if (Array.IndexOf(CollectionMaps.SetTargets, definition) >= 0)
        {
            return Method(nameof(EmptySet), [arguments[0], to]);
        }

        return Array.IndexOf(CollectionMaps.DictionaryTargets, definition) >= 0
            ? Method(nameof(EmptyDictionary), [arguments[0], arguments[1], to])
            : null;
    }

    private static MethodInfo? Method(string name, Type[] arguments)
        => typeof(CollectionCopies).GetMethod(name)!.MakeGenericMethod(arguments);

    public static TTo[]? CopyArray<TFrom, TTo>(TFrom source)
        where TFrom : IEnumerable<TTo>
    {
        if (source is null)
        {
            return null;
        }

        if (source is ICollection<TTo> collection)
        {
            TTo[] copy = new TTo[collection.Count];
            collection.CopyTo(copy, 0);
            return copy;
        }

        return [.. source];
    }

    public static TTarget CopyList<TFrom, TElement, TTarget>(TFrom source)
        where TFrom : IEnumerable<TElement>
        => source is null ? default! : (TTarget)(object)new List<TElement>(source);

    /// <summary>A set keeps the comparer of the original where that is a <see cref="HashSet{T}"/> of the same element type.</summary>
    public static TTarget CopySet<TFrom, TElement, TTarget>(TFrom source)
        where TFrom : IEnumerable<TElement>
    {
        if (source is null)
        {
            return default!;
        }

        return (TTarget)(object)(source is HashSet<TElement> set
            ? new HashSet<TElement>(set, set.Comparer)
            : new HashSet<TElement>(source));
    }

    /// <summary>A dictionary keeps the comparer of the original where that is a <see cref="Dictionary{TKey, TValue}"/>.</summary>
    public static TTarget CopyDictionary<TFrom, TKey, TValue, TTarget>(TFrom source)
        where TFrom : IEnumerable<KeyValuePair<TKey, TValue>>
        where TKey : notnull
    {
        if (source is null)
        {
            return default!;
        }

        Dictionary<TKey, TValue> copy = source is Dictionary<TKey, TValue> dictionary
            ? new Dictionary<TKey, TValue>(dictionary.Count, dictionary.Comparer)
            : new Dictionary<TKey, TValue>();

        foreach (KeyValuePair<TKey, TValue> entry in source)
        {
            copy.Add(entry.Key, entry.Value);
        }

        return (TTarget)(object)copy;
    }

    public static TTo[] EmptyArray<TTo>() => [];

    public static TTarget EmptyList<TElement, TTarget>() => (TTarget)(object)new List<TElement>();

    public static TTarget EmptySet<TElement, TTarget>() => (TTarget)(object)new HashSet<TElement>();

    public static TTarget EmptyDictionary<TKey, TValue, TTarget>()
        where TKey : notnull
        => (TTarget)(object)new Dictionary<TKey, TValue>();
}
