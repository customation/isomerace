using System.Reflection;
using System.Runtime.InteropServices;

namespace IsomerAce;

/// <summary>
/// Maps a collection element by element: for collection members inside
/// compiled mappers, and for a sequence given to <c>MapAll</c>.
/// </summary>
internal static class CollectionMaps
{
    internal static readonly Type[] ListTargets =
    [
        typeof(List<>), typeof(IEnumerable<>), typeof(ICollection<>), typeof(IList<>),
        typeof(IReadOnlyCollection<>), typeof(IReadOnlyList<>),
    ];

    internal static readonly Type[] SetTargets = [typeof(HashSet<>), typeof(ISet<>), typeof(IReadOnlySet<>)];

    internal static readonly Type[] DictionaryTargets =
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

    /// <summary>
    /// The <c>T</c> of the <see cref="IEnumerable{T}"/> a type is; null for a string, a non-collection and an
    /// array that is no such sequence: one of more than one dimension, or whose first index is not 0.
    /// </summary>
    public static Type? ElementType(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        if (type.IsArray)
        {
            Type element = type.GetElementType()!;
            return type == element.MakeArrayType() ? element : null;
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
    /// pair's own: for a source that is not registered. Null gives null. An element
    /// that fails is named by its place (see <see cref="Failure{TTo}"/>).
    /// </summary>
    public static TTo[]? MapToArray<TFrom, TTo>(IEnumerable<TFrom>? source, Func<TFrom, TTo> map)
    {
        if (source == null)
        {
            return null;
        }

        int index = 0;

        try
        {
            if (source is TFrom[] items)
            {
                TTo[] mapped = new TTo[items.Length];

                for (; index < items.Length; index++)
                {
                    mapped[index] = map(items[index]);
                }

                return mapped;
            }

            // Reading the sequence can fail too: the element it fails at is named as the others are.
            List<TTo> result = source.TryGetNonEnumeratedCount(out int count) ? new(count) : [];

            foreach (TFrom item in source)
            {
                result.Add(map(item));
                index++;
            }

            return [.. result];
        }
        catch (Exception error) when (!UserReports.IsReported(error))
        {
            throw Failure<TTo>(index, error);
        }
    }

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

    /// <summary>The most a count given by a sequence sizes a collection for before anything is read; a wrong count is not trusted further.</summary>
    private const int MostPreSized = 1 << 20;

    /// <summary>The size a collection starts with for a <paramref name="count"/> a sequence gave: -1 when it gave none.</summary>
    private static int PreSize(int count) => count < 0 ? -1 : Math.Min(count, MostPreSized);

    /// <summary>A type as a message names it: a nullable value type as its value type with a question mark.</summary>
    private static string TypeName<T>()
        => Nullable.GetUnderlyingType(typeof(T)) is Type core ? core.Name + "?" : typeof(T).Name;

    /// <summary>What a source's collection says of an element that cannot be read: its place and what went wrong.</summary>
    /// <param name="index">The element's place in the sequence.</param>
    /// <param name="error">What was thrown, and not reported by the source yet.</param>
    private static InvalidOperationException Failure<TTo>(int index, Exception error)
        => new($"The element at index {index} could not be read as {TypeName<TTo>()}: {error.Message}", error);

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
    /// pair's own: for a source that is not registered. Null gives null. An element
    /// that fails is named by its place (see <see cref="Failure{TTo}"/>).
    /// </summary>
    public static HashSet<TTo>? MapToHashSet<TFrom, TTo>(IEnumerable<TFrom>? source, Func<TFrom, TTo> map)
    {
        if (source == null)
        {
            return null;
        }

        HashSet<TTo> result = [];
        int index = 0;

        try
        {
            foreach (TFrom item in source)
            {
                result.Add(map(item));
                index++;
            }
        }
        catch (Exception error) when (!UserReports.IsReported(error))
        {
            throw Failure<TTo>(index, error);
        }

        return result;
    }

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
    /// pair's own: for a source that is not registered. Null gives null. An element
    /// that fails is named by its place (see <see cref="Failure{TTo}"/>).
    /// </summary>
    public static List<TTo>? MapToList<TFrom, TTo>(IEnumerable<TFrom>? source, Func<TFrom, TTo> map)
    {
        if (source == null)
        {
            return null;
        }

        List<TTo> result = source.TryGetNonEnumeratedCount(out int count) ? new(count) : [];
        int index = 0;

        try
        {
            foreach (TFrom item in source)
            {
                result.Add(map(item));
                index++;
            }
        }
        catch (Exception error) when (!UserReports.IsReported(error))
        {
            throw Failure<TTo>(index, error);
        }

        return result;
    }

    /// <summary>
    /// The key and value types of a dictionary a user source builds from its entries (<see cref="Dictionary{TKey, TValue}"/>,
    /// <see cref="IDictionary{TKey, TValue}"/> and <see cref="IReadOnlyDictionary{TKey, TValue}"/>); null for any other type.
    /// </summary>
    public static (Type Key, Type Value)? DescribeDictionary(Type to)
        => to.IsGenericType && Array.IndexOf(DictionaryTargets, to.GetGenericTypeDefinition()) >= 0
            ? (to.GenericTypeArguments[0], to.GenericTypeArguments[1])
            : null;

    /// <summary>
    /// A dictionary of the entries a source's sequence gives, each value made by the method given and
    /// not the pair's own: for a source that is not registered. Null gives null. A key that comes
    /// twice keeps the later entry. An entry that fails is named by its key (see <see cref="EntryFailure{TTo, TKey}"/>).
    /// </summary>
    public static Dictionary<TKey, TTo>? MapToDictionary<TKey, TFrom, TTo>(IEnumerable<KeyValuePair<TKey, TFrom>>? source, Func<TFrom, TTo> map)
        where TKey : notnull
        => source == null
            ? null
            : EachToDictionary<IEnumerator<KeyValuePair<TKey, TFrom>>, TKey, TFrom, TTo>(
                source.GetEnumerator(), source.TryGetNonEnumeratedCount(out int count) ? count : -1, map);

    /// <summary>
    /// A list of what <paramref name="items"/> gives, each mapped by <paramref name="map"/>. The enumerator is
    /// a type argument, so that a struct is used without boxing and its calls are direct. Disposed here.
    /// An element that fails is named by its place (see <see cref="Failure{TTo}"/>).
    /// </summary>
    /// <param name="items">The enumerator, not yet moved.</param>
    /// <param name="count">How many elements there are, or -1 when that is not known.</param>
    /// <param name="map">Maps one element.</param>
    public static List<TTo> EachToList<TEnumerator, TFrom, TTo>(TEnumerator items, int count, Func<TFrom, TTo> map)
        where TEnumerator : IEnumerator<TFrom>
    {
        List<TTo> result = PreSize(count) is int size and >= 0 ? new(size) : [];
        int index = 0;

        try
        {
            while (items.MoveNext())
            {
                result.Add(map(items.Current));
                index++;
            }
        }
        catch (Exception error) when (!UserReports.IsReported(error))
        {
            throw Failure<TTo>(index, error);
        }
        finally
        {
            items.Dispose();
        }

        return result;
    }

    /// <summary>As <see cref="EachToList{TEnumerator, TFrom, TTo}"/>, for an array.</summary>
    /// <param name="items">The enumerator, not yet moved.</param>
    /// <param name="count">How many elements there are, or -1 when that is not known.</param>
    /// <param name="map">Maps one element.</param>
    public static TTo[] EachToArray<TEnumerator, TFrom, TTo>(TEnumerator items, int count, Func<TFrom, TTo> map)
        where TEnumerator : IEnumerator<TFrom>
    {
        // A count that is wrong costs a copy, not a wrong result; one that is too large to believe is not believed.
        TTo[] result = count > 0 ? new TTo[PreSize(count)] : [];
        int index = 0;

        try
        {
            while (items.MoveNext())
            {
                if (index == result.Length)
                {
                    Array.Resize(ref result, Math.Max(4, index * 2));
                }

                result[index] = map(items.Current);
                index++;
            }
        }
        catch (Exception error) when (!UserReports.IsReported(error))
        {
            throw Failure<TTo>(index, error);
        }
        finally
        {
            items.Dispose();
        }

        if (index != result.Length)
        {
            Array.Resize(ref result, index);
        }

        return result;
    }

    /// <summary>As <see cref="EachToList{TEnumerator, TFrom, TTo}"/>, for a set.</summary>
    /// <param name="items">The enumerator, not yet moved.</param>
    /// <param name="count">How many elements there are, or -1 when that is not known.</param>
    /// <param name="map">Maps one element.</param>
    public static HashSet<TTo> EachToHashSet<TEnumerator, TFrom, TTo>(TEnumerator items, int count, Func<TFrom, TTo> map)
        where TEnumerator : IEnumerator<TFrom>
    {
#if NET
        HashSet<TTo> result = PreSize(count) is int size and >= 0 ? new(size) : [];
#else
        HashSet<TTo> result = [];
#endif
        int index = 0;

        try
        {
            while (items.MoveNext())
            {
                result.Add(map(items.Current));
                index++;
            }
        }
        catch (Exception error) when (!UserReports.IsReported(error))
        {
            throw Failure<TTo>(index, error);
        }
        finally
        {
            items.Dispose();
        }

        return result;
    }

    /// <summary>
    /// As <see cref="EachToList{TEnumerator, TFrom, TTo}"/>, for a dictionary of the entries
    /// <paramref name="items"/> gives. A key that comes twice keeps the later entry. An entry that
    /// fails is named by its key; a failure of the sequence itself by the key last read.
    /// </summary>
    /// <param name="items">The enumerator, not yet moved.</param>
    /// <param name="count">How many entries there are, or -1 when that is not known.</param>
    /// <param name="map">Maps the value of one entry.</param>
    public static Dictionary<TKey, TTo> EachToDictionary<TEnumerator, TKey, TFrom, TTo>(TEnumerator items, int count, Func<TFrom, TTo> map)
        where TEnumerator : IEnumerator<KeyValuePair<TKey, TFrom>>
        where TKey : notnull
    {
        Dictionary<TKey, TTo> result = PreSize(count) is int size and >= 0 ? new(size) : [];
        TKey key = default!;

        // Whether the value of an entry is being read, as opposed to the sequence of them.
        bool read = false;
        bool keyless = false;

        try
        {
            while (items.MoveNext())
            {
                KeyValuePair<TKey, TFrom> entry = items.Current;
                key = entry.Key;
                read = true;

                if (key is null)
                {
                    keyless = true;
                    throw new InvalidOperationException("An entry has no key.");
                }

                result[key] = map(entry.Value);
            }
        }
        catch (Exception error) when (!keyless && !UserReports.IsReported(error))
        {
            // A key that cannot be read is named by its own text, and is no failure of the entry before it.
            throw EntryFailure<TTo, TKey>(read && error is not KeyException, key, error);
        }
        finally
        {
            items.Dispose();
        }

        return result;
    }

    /// <summary>What a source's dictionary says of an entry that cannot be read: its key and what went wrong.</summary>
    /// <param name="read">Whether it is the value of an entry that failed; if not, the sequence itself did.</param>
    /// <param name="key">The key of the entry last read.</param>
    /// <param name="error">What was thrown, and not reported by the source yet.</param>
    private static InvalidOperationException EntryFailure<TTo, TKey>(bool read, TKey key, Exception error)
        => new(read
            ? $"The entry '{key}' could not be read as {TypeName<TTo>()}: {error.Message}"
            : $"The entries could not be read: {error.Message}", error);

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
