using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace IsomerAce;

/// <summary>
/// The kind of a source declared as <typeparamref name="TSource"/>, found
/// once per pair of types. Mapping one item does not look here: the pair's
/// compiled method already is the kind's method
/// (<see cref="Routes.One{TSource, TTarget}"/>).
/// </summary>
internal static class Route<TSource, TTarget>
{
    /// <summary>Null for a plain object, a dictionary, and for <see cref="object"/>.</summary>
    public static readonly SourceKind? Kind = typeof(TSource) == typeof(object) ? null : SourceKinds.Find(typeof(TSource));
}

/// <summary>
/// How a source declared as <typeparamref name="TSource"/> that holds many
/// items becomes a list. Apart from <see cref="Route{TSource, TTarget}"/>, so
/// that mapping one item never pays for it and never fails on it.
/// </summary>
internal static class RouteMany<TSource, TTarget>
{
    public static readonly Func<TSource, List<TTarget>> Many = Routes.Many<TSource, TTarget>();
}

/// <summary>As <see cref="RouteMany{TSource, TTarget}"/>, for a list made without blocking.</summary>
internal static class RouteManyAsync<TSource, TTarget>
{
    public static readonly Func<TSource, CancellationToken, Task<List<TTarget>>> Many = Routes.ManyAsync<TSource, TTarget>();
}

/// <summary>As <see cref="RouteMany{TSource, TTarget}"/>, for targets handed out one at a time.</summary>
internal static class RouteStream<TSource, TTarget>
{
    public static readonly Func<TSource, IEnumerable<TTarget>> Stream = Routes.Stream<TSource, TTarget>();
}

/// <summary>As <see cref="RouteStream{TSource, TTarget}"/>, reading without blocking.</summary>
internal static class RouteStreamAsync<TSource, TTarget>
{
    public static readonly Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>> Stream = Routes.StreamAsync<TSource, TTarget>();
}

internal static class Routes
{
    /// <summary>
    /// The method for a pair whose source is not read member by member, or
    /// null for a pair the engine compiles a method for: the usual case.
    /// </summary>
    public static Func<TSource, TTarget>? One<TSource, TTarget>()
    {
        Type type = typeof(TSource);
        SourceKind? kind = Route<TSource, TTarget>.Kind;

        if (type == typeof(object))
        {
            // An object as an object is itself; as anything else it is mapped as the class it is.
            Func<object?, TTarget> byType = typeof(TTarget) == typeof(object)
                ? source => (TTarget)source!
                : source => source is null ? default! : RuntimeRoutes<TTarget>.For(source.GetType()).One(source);
            return (Func<TSource, TTarget>)(object)byType;
        }

        if (kind != null)
        {
            return kind.One<TSource, TTarget>() ?? (_ => throw HoldsMany(kind.Name));
        }

        // A list has no members to fill an object from; say what to call instead.
        if (IsSequence(type) && SourceBinding.IsObject(typeof(TTarget)))
        {
            return _ => throw HoldsMany(Name(type));
        }

        return null;
    }

    public static Func<TSource, List<TTarget>> Many<TSource, TTarget>()
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            Func<object, List<TTarget>> byType = sources => RuntimeRoutes<TTarget>.Of(sources).Many(sources);
            return (Func<TSource, List<TTarget>>)(object)byType;
        }

        SourceKind? kind = Route<TSource, TTarget>.Kind;
        if (kind?.Many<TSource, TTarget>() is { } many)
        {
            return many;
        }

        if (!IsSequence(type))
        {
            return _ => throw NotMany(type, kind);
        }

        return CollectionMaps.ElementType(type) is Type element
            ? (Func<TSource, List<TTarget>>)Invoke(typeof(Routes), nameof(Each), type, element, typeof(TTarget))
            : EachObject<TSource, TTarget>();
    }

    /// <summary>As <see cref="One"/>, for filling an existing target.</summary>
    public static Action<TSource, TTarget>? Fill<TSource, TTarget>()
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            Action<object?, TTarget> byType = (source, target) =>
            {
                if (source is not null)
                {
                    RuntimeRoutes<TTarget>.For(source.GetType()).Fill(source, target);
                }
            };

            return (Action<TSource, TTarget>)(object)byType;
        }

        if (Route<TSource, TTarget>.Kind is SourceKind kind)
        {
            return kind.Fill<TSource, TTarget>() ?? ((_, _) => throw HoldsMany(kind.Name));
        }

        return IsSequence(type) && SourceBinding.IsObject(typeof(TTarget))
            ? (_, _) => throw HoldsMany(Name(type))
            : null;
    }

    /// <summary>As <see cref="Many"/>, reading a source that can be read without blocking so; any other is mapped by <see cref="Many"/>.</summary>
    public static Func<TSource, CancellationToken, Task<List<TTarget>>> ManyAsync<TSource, TTarget>()
    {
        if (typeof(TSource) == typeof(object))
        {
            Func<object, CancellationToken, Task<List<TTarget>>> byType
                = (sources, cancellationToken) => RuntimeRoutes<TTarget>.Of(sources).ManyAsync(sources, cancellationToken);
            return (Func<TSource, CancellationToken, Task<List<TTarget>>>)(object)byType;
        }

        if (Route<TSource, TTarget>.Kind?.ManyAsync<TSource, TTarget>() is { } read)
        {
            return read;
        }

        return (sources, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(RouteMany<TSource, TTarget>.Many(sources));
        };
    }

    /// <summary>The targets of every item a <typeparamref name="TSource"/> holds, handed out as the items are read.</summary>
    public static Func<TSource, IEnumerable<TTarget>> Stream<TSource, TTarget>()
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            Func<object, IEnumerable<TTarget>> byType = sources => RuntimeRoutes<TTarget>.Of(sources).Stream(sources);
            return (Func<TSource, IEnumerable<TTarget>>)(object)byType;
        }

        SourceKind? kind = Route<TSource, TTarget>.Kind;
        if (kind?.Stream<TSource, TTarget>() is { } stream)
        {
            return stream;
        }

        if (kind?.Many<TSource, TTarget>() is { } many)
        {
            // A source whose items are mapped all at once (a table) hands out the list it makes.
            return sources => many(sources);
        }

        if (!IsSequence(type))
        {
            return _ => throw NotMany(type, kind);
        }

        return CollectionMaps.ElementType(type) is Type element
            ? (Func<TSource, IEnumerable<TTarget>>)Invoke(typeof(Routes), nameof(StreamEach), type, element, typeof(TTarget))
            : sources =>
            {
                ArgumentNullException.ThrowIfNull(sources);

                // Items of one kind may belong together, as for MapAll: the kind decides.
                return OfOneKind(sources) is ({ } kind, { } items) && kind.StreamTogether<object, TTarget>(items) is { } together
                    ? together
                    : Streams.Each(((IEnumerable)sources).Cast<object?>(), item => RuntimeRoutes<TTarget>.One(item), null);
            };
    }

    /// <summary>
    /// The kind of the first element of a collection that does not say what it holds (an <c>ArrayList</c>),
    /// and its elements; nothing where it is empty or its first element is of no kind.
    /// </summary>
    private static (SourceKind? Kind, IEnumerable<object>? Items) OfOneKind(object sources)
        => sources is ICollection { Count: > 0 } items
            && items.Cast<object?>().First() is object first
            && SourceKinds.Find(first.GetType()) is SourceKind kind
                ? (kind, items.Cast<object>())
                : (null, null);

    /// <summary>
    /// What a source that is not a sequence is told when many items are asked of it: an
    /// asynchronous sequence is read by <c>StreamAsync</c>; an array may be of more than one dimension;
    /// anything else is one item.
    /// </summary>
    private static InvalidOperationException NotMany(Type type, SourceKind? kind)
        => NoSequence(type) ?? (AsyncElementType(type) is not null
            ? new($"{Capitalized(Name(type))} is read without blocking. Use StreamAsync.")
            : new($"{Capitalized(kind?.Name ?? Name(type))} is one item. Use Map."));

    /// <summary>The refusal of an array that is no sequence of its elements, as items to read or to write; null for any other type.</summary>
    public static InvalidOperationException? NoSequence(Type type)
        => IsArrayOnly(type)
            ? new($"{Name(type)} is an array {(type.GetArrayRank() > 1 ? "of more than one dimension" : "whose first index is not 0")}, "
                + "which is not a sequence of items. Give its items as a list.")
            : null;

    private static bool IsArrayOnly(Type type) => type.IsArray && CollectionMaps.ElementType(type) is null;

    /// <summary>
    /// As <see cref="Stream"/>, reading without blocking: a reader, an input, an asynchronous sequence.
    /// Items in memory are handed out as <see cref="Stream"/> hands them out.
    /// </summary>
    public static Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>> StreamAsync<TSource, TTarget>()
    {
        Type type = typeof(TSource);

        if (type == typeof(object))
        {
            Func<object, CancellationToken, IAsyncEnumerable<TTarget>> byType
                = (sources, cancellationToken) => RuntimeRoutes<TTarget>.Of(sources).StreamAsync(sources, cancellationToken);
            return (Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>>)(object)byType;
        }

        if (Route<TSource, TTarget>.Kind?.StreamAsync<TSource, TTarget>() is { } read)
        {
            return read;
        }

        if (AsyncElementType(type) is Type element)
        {
            return (Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>>)Invoke(
                typeof(Routes), nameof(StreamEachAsync), type, element, typeof(TTarget));
        }

        return (sources, cancellationToken) => Streams.Async(RouteStream<TSource, TTarget>.Stream(sources), cancellationToken);
    }

    /// <summary>The <c>T</c> of the <see cref="IAsyncEnumerable{T}"/> a type is, or null.</summary>
    private static Type? AsyncElementType(Type type)
    {
        foreach (Type implemented in type.IsInterface ? [type, .. type.GetInterfaces()] : type.GetInterfaces())
        {
            if (implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
            {
                return implemented.GenericTypeArguments[0];
            }
        }

        return null;
    }

    /// <summary>
    /// How the elements of a sequence are handed out one at a time: each by its kind; else folded where
    /// the target collects from them (flat objects, or dictionaries whose first one has the keys), else
    /// each by the pair's method.
    /// </summary>
    private static (Func<TElement, TTarget>? Map, CompiledFold<TElement, TTarget>? Fold, Func<TElement, CompiledFold<TElement, TTarget>?>? FoldOf)
        Elements<TElement, TTarget>()
    {
        if (Route<TElement, TTarget>.Kind is SourceKind kind)
        {
            return (kind.Session<TElement, TTarget>() ?? Mapper<TElement, TTarget>.Compiled, null, null);
        }

        if (Mapper<TElement, TTarget>.Folding is { } fold)
        {
            return (null, fold, null);
        }

        return KeyedFolds<TElement, TTarget>.Possible
            ? (Mapper<TElement, TTarget>.Compiled, null, KeyedFolds<TElement, TTarget>.For)
            : (Mapper<TElement, TTarget>.Compiled, null, null);
    }

    private static Func<TSource, IEnumerable<TTarget>> StreamEach<TSource, TElement, TTarget>() where TSource : IEnumerable<TElement>
        => sources =>
        {
            ArgumentNullException.ThrowIfNull(sources);

            // Elements of a kind that belong together (rows of a join) are folded as the kind folds them.
            if (Route<TElement, TTarget>.Kind?.StreamTogether<TElement, TTarget>(sources) is { } together)
            {
                return together;
            }

            (Func<TElement, TTarget>? map, CompiledFold<TElement, TTarget>? fold, Func<TElement, CompiledFold<TElement, TTarget>?>? foldOf)
                = Elements<TElement, TTarget>();
            return Streams.Each(sources, map, fold, foldOf);
        };

    private static Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>> StreamEachAsync<TSource, TElement, TTarget>()
        where TSource : IAsyncEnumerable<TElement>
        => (sources, cancellationToken) =>
        {
            ArgumentNullException.ThrowIfNull(sources);
            (Func<TElement, TTarget>? map, CompiledFold<TElement, TTarget>? fold, Func<TElement, CompiledFold<TElement, TTarget>?>? foldOf)
                = Elements<TElement, TTarget>();
            return Streams.EachAsync(sources, map, fold, foldOf, cancellationToken);
        };

    /// <summary>Calls a parameterless generic static method, letting what it throws through as it is.</summary>
    public static object Invoke(Type owner, string method, params Type[] typeArguments)
    {
        try
        {
            return owner.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
                .MakeGenericMethod(typeArguments)
                .Invoke(null, null)!;
        }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(wrapped.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// A sequence of items, as opposed to one item: not text, not a dictionary read by key, not an array of
    /// more than one dimension, not a type with a source registered.
    /// </summary>
    public static bool IsSequence(Type type)
        => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type) && DictionarySource.Lookup(type) == null
            && !IsArrayOnly(type) && !MapSources.IsRegistered(type);

    private static Func<TSource, List<TTarget>> Each<TSource, TElement, TTarget>() where TSource : IEnumerable<TElement>
    {
        if (Route<TElement, TTarget>.Kind is not SourceKind kind)
        {
            return sources => CollectionMaps.MapMany<TElement, TTarget>(sources);
        }

        return sources =>
        {
            ArgumentNullException.ThrowIfNull(sources);

            if (kind.Together<TElement, TTarget>(sources) is { } together)
            {
                return together;
            }

            // Elements of a kind are usually of one shape; the kind may remember it for the length of the call.
            Func<TElement, TTarget> map = kind.Session<TElement, TTarget>() ?? Mapper<TElement, TTarget>.Compiled;

            if (sources is List<TElement> list)
            {
                List<TTarget> mapped = new(list.Count);
                foreach (TElement item in CollectionsMarshal.AsSpan(list))
                {
                    mapped.Add(map(item));
                }

                return mapped;
            }

            if (sources is TElement[] array)
            {
                List<TTarget> mapped = new(array.Length);
                foreach (TElement item in array)
                {
                    mapped.Add(map(item));
                }

                return mapped;
            }

            List<TTarget> result = sources.TryGetNonEnumeratedCount(out int count) ? new(count) : [];
            foreach (TElement item in sources)
            {
                result.Add(map(item));
            }

            return result;
        };
    }

    /// <summary>For sequences that do not say what they hold (an <c>ArrayList</c>): each element as what it is.</summary>
    private static Func<TSource, List<TTarget>> EachObject<TSource, TTarget>() => sources =>
    {
        ArgumentNullException.ThrowIfNull(sources);

        // Items of one kind may belong together (rows that fold into fewer objects): the kind decides.
        if (OfOneKind(sources) is ({ } kind, { } items) && kind.Together<object, TTarget>(items) is { } together)
        {
            return together;
        }

        List<TTarget> result = sources is ICollection collection ? new(collection.Count) : [];
        foreach (object? item in (IEnumerable)sources)
        {
            result.Add(RuntimeRoutes<TTarget>.One(item));
        }

        return result;
    };

    private static InvalidOperationException HoldsMany(string name)
        => new($"{Capitalized(name)} holds many items. Use MapAll.");

    internal static string Capitalized(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>A type's name as it is written: <c>List&lt;Order&gt;</c>.</summary>
    internal static string Name(Type type)
    {
        if (type.IsArray)
        {
            // The brackets of the outer array come first: an array of int[,] is an int[][,].
            string brackets = "";

            for (; type.IsArray; type = type.GetElementType()!)
            {
                brackets += $"[{new string(',', type.GetArrayRank() - 1)}]";
            }

            return Name(type) + brackets;
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        int tick = type.Name.IndexOf('`');
        string bare = tick < 0 ? type.Name : type.Name[..tick];
        return $"{bare}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>";
    }
}

/// <summary>For sources declared as <see cref="object"/>: the routes of what they really are.</summary>
internal static class RuntimeRoutes<TTarget>
{
    internal sealed record Entry(
        Type SourceType,
        Func<object, TTarget> One,
        Func<object, TTarget, TTarget> Fill,
        Func<object, List<TTarget>> Many,
        Func<object, CancellationToken, Task<List<TTarget>>> ManyAsync,
        Func<object, IEnumerable<TTarget>> Stream,
        Func<object, CancellationToken, IAsyncEnumerable<TTarget>> StreamAsync,
        Func<object, Func<object, TTarget>> Bind);

    private static readonly Lock Gate = new();
    private static volatile Entry[] _entries = [];

    /// <summary>One item declared as an object, mapped as the class it is; null gives the default.</summary>
    public static TTarget One(object? source) => source is null ? default! : For(source.GetType()).One(source);

    /// <summary>The entry of the class of <paramref name="sources"/>, which holds many items.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    public static Entry Of(object sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return For(sources.GetType());
    }

    public static Entry For(Type sourceType)
    {
        foreach (Entry entry in _entries)
        {
            if (entry.SourceType == sourceType)
            {
                return entry;
            }
        }

        Entry added = sourceType == typeof(object)
            ? PlainObject()
            : (Entry)Routes.Invoke(typeof(RuntimeRoutes<TTarget>), nameof(Create), sourceType);

        lock (Gate)
        {
            foreach (Entry entry in _entries)
            {
                if (entry.SourceType == sourceType)
                {
                    return entry;
                }
            }

            _entries = [added, .. _entries];
        }

        return added;
    }

    /// <summary>
    /// An object of no class of its own has nothing to map from. As an
    /// <see cref="object"/> it is itself; as anything else it is an error.
    /// </summary>
    private static Entry PlainObject()
    {
        if (typeof(TTarget) != typeof(object))
        {
            throw new InvalidOperationException("A plain Object has nothing to map from.");
        }

        Func<object, TTarget> itself = source => (TTarget)source;
        return new Entry(
            typeof(object),
            itself,
            (_, _) => throw new InvalidOperationException("A plain Object has nothing to fill from."),
            _ => throw OneItem(),
            (_, _) => throw OneItem(),
            _ => throw OneItem(),
            (_, _) => throw OneItem(),
            _ => itself);
    }

    private static InvalidOperationException OneItem() => new("A plain Object is one item. Use Map.");

    private static Entry Create<TSource>()
    {
        return new Entry(
            typeof(TSource),
            source => Mapper<TSource, TTarget>.Map((TSource)source),
            (source, target) => Mapper<TSource, TTarget>.Map((TSource)source, target),
            sources => RouteMany<TSource, TTarget>.Many((TSource)sources),
            (sources, cancellationToken) => RouteManyAsync<TSource, TTarget>.Many((TSource)sources, cancellationToken),
            sources => RouteStream<TSource, TTarget>.Stream((TSource)sources),
            (sources, cancellationToken) => RouteStreamAsync<TSource, TTarget>.Stream((TSource)sources, cancellationToken),
            source =>
            {
                Func<TSource, TTarget> bound = Mapper<TTarget>.For((TSource)source);
                return item => bound((TSource)item);
            });
    }
}
