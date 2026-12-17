using System.Collections;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Customation.IsomerAce;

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
                : source => Mapper<TTarget>.Map(source);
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
            Func<object, List<TTarget>> byType = sources => Mapper<TTarget>.MapAll(sources);
            return (Func<TSource, List<TTarget>>)(object)byType;
        }

        SourceKind? kind = Route<TSource, TTarget>.Kind;
        if (kind?.Many<TSource, TTarget>() is { } many)
        {
            return many;
        }

        if (!IsSequence(type))
        {
            string name = kind?.Name ?? Name(type);
            return _ => throw new InvalidOperationException($"{Capitalized(name)} is one item. Use Map.");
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
            Action<object?, TTarget> byType = (source, target) => Mapper<TTarget>.Map(source, target);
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

    /// <summary>A sequence of items, as opposed to one item: not text, not a dictionary read by key, not a type with a source registered.</summary>
    private static bool IsSequence(Type type)
        => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type) && DictionarySource.Lookup(type) == null
            && !MapSources.IsRegistered(type);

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
        if (sources is ICollection { Count: > 0 } items
            && items.Cast<object?>().First() is object first
            && SourceKinds.Find(first.GetType()) is SourceKind kind
            && kind.Together<object, TTarget>(items.Cast<object>()) is { } together)
        {
            return together;
        }

        List<TTarget> result = sources is ICollection collection ? new(collection.Count) : [];
        foreach (object? item in (IEnumerable)sources)
        {
            result.Add(Mapper<TTarget>.Map(item));
        }

        return result;
    };

    private static InvalidOperationException HoldsMany(string name)
        => new($"{Capitalized(name)} holds many items. Use MapAll.");

    private static string Capitalized(string name) => char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>A type's name as it is written: <c>List&lt;Order&gt;</c>.</summary>
    private static string Name(Type type)
    {
        if (type.IsArray)
        {
            return Name(type.GetElementType()!) + "[]";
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
    public sealed record Entry(
        Type SourceType,
        Func<object, TTarget> One,
        Func<object, TTarget, TTarget> Fill,
        Func<object, List<TTarget>> Many,
        Func<object, Func<object, TTarget>> Bind);

    private static readonly Lock Gate = new();
    private static volatile Entry[] _entries = [];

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
            _ => throw new InvalidOperationException("A plain Object is one item. Use Map."),
            _ => itself);
    }

    private static Entry Create<TSource>()
    {
        return new Entry(
            typeof(TSource),
            source => Mapper<TSource, TTarget>.Map((TSource)source),
            (source, target) => Mapper<TTarget>.Map((TSource)source, target),
            sources => RouteMany<TSource, TTarget>.Many((TSource)sources),
            source =>
            {
                Func<TSource, TTarget> bound = Mapper<TTarget>.For((TSource)source);
                return item => bound((TSource)item);
            });
    }
}
