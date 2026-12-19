using System.Linq.Expressions;

namespace IsomerAce;

/// <summary>
/// Maps a <typeparamref name="TSource"/> to a <typeparamref name="TTarget"/>
/// with a method compiled for the pair on first use. The form of
/// <see cref="Mapper{TTarget}"/> that names both types: for configuring a
/// pair, asking what it leaves unmapped, and using it inside a query.
/// </summary>
/// <remarks>
/// <para>
/// The target is built through its parameterless constructor, or else through
/// the constructor whose parameters the source can fill (a record). Then its
/// public properties and fields are set. Each takes the source's value named
/// by a <see cref="SourceNameAttribute"/> or <c>[Column]</c>, else the one of
/// its own name: a public property or field of an object, a key of a
/// dictionary. Case and underscores do not matter. On an object, a name with
/// no such member is tried as a path: <c>CustomerName</c> is <c>Name</c> of
/// <c>Customer</c>. Target members without a source are left alone.
/// </para>
/// <para>
/// Values are converted where the types differ: numbers, enums (to and from
/// numbers and names), strings, collections element by element, and nested
/// objects through their own <see cref="Mapper{TSource, TTarget}"/>.
/// A value of the same type is copied as it is, so a nested object of the
/// same class is shared, not cloned, and so is a list unless the pair says
/// <see cref="MapConfiguration{TSource, TTarget}.CopyCollections"/>. A null value, or a null object on the
/// path to it, gives the target type's default. A pair with no conversion
/// is an error when the mapper is compiled.
/// </para>
/// <para>
/// A class mapped to itself gives a new object with the same values in its
/// public members: a copy one level deep (with collections of its own where
/// the pair says so, see <see cref="MapConfiguration{TSource, TTarget}.CopyCollections"/> and
/// <see cref="MapConfiguration{TSource, TTarget}.EmptyCollectionsForNull"/>), and <see cref="MapAll"/> does the
/// same per element. A class that keeps its state elsewhere is not copied
/// faithfully. A struct is assigned, which copies it. An abstract class or an
/// interface cannot be mapped to itself: there is nothing to build.
/// </para>
/// <para>
/// The reverse of a flattened name works too: a target member <c>Customer</c>
/// with no source of that name is built from <c>CustomerName</c>,
/// <c>CustomerId</c> and so on, so a pair maps both ways without configuration.
/// </para>
/// <para>
/// This form is for sources whose type says what they hold: objects and
/// dictionaries. Rows, tables and readers are mapped through
/// <see cref="Mapper{TTarget}"/>; a pair with one of them as its source maps
/// one item, and cannot be configured, projected or asked what it leaves unmapped.
/// </para>
/// </remarks>
public static class Mapper<TSource, TTarget>
{
    private static MapOptions _options = new();
    private static readonly Lock Gate = new();
    private static volatile Func<TSource, TTarget>? _create;
    private static volatile Action<TSource, TTarget>? _fill;
    private static volatile Expression<Func<TSource, TTarget>>? _projection;
    private static string[]? _unmapped;

    /// <summary>Stands for "this pair does not fold", so that the answer is one field, read once.</summary>
    private static readonly object NoFold = new();
    private static volatile object? _fold;

    internal static MapOptions Options => _options;

    /// <summary>
    /// Folds many sources into fewer targets, where the target collects from
    /// flat sources (a list of flat objects into orders that hold their
    /// lines); null for every other pair.
    /// </summary>
    internal static CompiledFold<TSource, TTarget>? Folding => (_fold ?? CompileFold()) as CompiledFold<TSource, TTarget>;

    private static object CompileFold()
    {
        lock (Gate)
        {
            return _fold ??= FindFold() ?? NoFold;
        }
    }

    private static CompiledFold<TSource, TTarget>? FindFold()
        => typeof(TTarget).IsValueType
            || TargetBinding.Collections(typeof(TTarget)).Count == 0
            || Routes.One<TSource, TTarget>() != null
                ? null
                : PlanEmitter.Fold<TSource, TTarget>(MapSources.For(typeof(TSource)), _options);

    /// <summary>
    /// The compiled mapping method, for callers that map many objects and
    /// want to hold on to it. After <see cref="Configure"/> this gives the
    /// method for the new configuration; one taken before stays as it was.
    /// </summary>
    public static Func<TSource, TTarget> Compiled => _create ?? Compile();

    private static Func<TSource, TTarget> Compile()
    {
        lock (Gate)
        {
            return _create ?? CompileCore();
        }
    }

    // A nested object is emitted as a call of its pair, not compiled here. Cyclic
    // pairs therefore do not acquire each other's compilation locks.
    private static Func<TSource, TTarget> CompileCore()
    {
        // A source that is not read member by member (a row, a reader, an
        // object of a class not known until run time) brings its own method.
        if (Routes.One<TSource, TTarget>() is { } route)
        {
            _unmapped = [];
            return _create = route;
        }

        MapOptions options = _options;
        MapSource source = MapSources.For(typeof(TSource));
        CompiledMap<TSource, TTarget> compiled = PlanEmitter.Create<TSource, TTarget>(source, options);
        Func<TSource, TTarget> map = source.Rooted(compiled.Map);

        if (options.PreserveReferences)
        {
            // What was made for which source is remembered from the outermost call to its return.
            Func<TSource, TTarget> inner = map;
            map = source =>
            {
                MapContext.Enter();
                try
                {
                    return inner(source);
                }
                finally
                {
                    MapContext.Exit();
                }
            };
        }

        _unmapped = compiled.Unmapped;
        return _create = map;
    }

    /// <summary>
    /// The mapping as an expression, for query providers that translate it
    /// and so fetch only the columns the target needs:
    /// <c>query.Select(Mapper&lt;Order, OrderDto&gt;.Projection)</c>, or
    /// <see cref="QueryableExtensions.MapTo{TSource, TTarget}"/>.
    /// </summary>
    /// <remarks>
    /// It builds the target directly from members of the source, without
    /// guarding paths against null; a provider that translates does that
    /// itself. A member whose type is already being built further out is left
    /// unset, derived pairs, preserved references and collections of their own do not apply, and members
    /// configured with <see cref="MapConfiguration{TSource, TTarget}.Set{TMember}(Expression{Func{TTarget, TMember}}, Func{TSource, TMember})"/>
    /// are an error: use <see cref="MapConfiguration{TSource, TTarget}.SetExpression"/>.
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// The source is a row, a table, a reader, or declared as <see cref="object"/>;
    /// or the target collects from the source (Lines from LinesId), which a query cannot do.
    /// </exception>
    public static Expression<Func<TSource, TTarget>> Projection
    {
        get
        {
            if (_projection == null)
            {
                lock (Gate)
                {
                    RequireOwnMethod();
                    _projection ??= PlanExpressions.Build<TSource, TTarget>(_options);
                }
            }

            return _projection;
        }
    }

    /// <summary>
    /// The target's members that nothing on the source fills and that are not
    /// ignored. Members a constructor parameter takes care of are not listed.
    /// </summary>
    /// <exception cref="NotSupportedException">The source is a row, a table, a reader, or declared as <see cref="object"/>.</exception>
    public static IReadOnlyList<string> UnmappedMembers
    {
        get
        {
            RequireOwnMethod();
            _ = Compiled;
            return _unmapped!;
        }
    }

    /// <summary>
    /// Throws when <see cref="UnmappedMembers"/> is not empty, naming them.
    /// For a test or start-up check that a target is filled completely.
    /// </summary>
    /// <exception cref="InvalidOperationException">Members are left unmapped.</exception>
    /// <exception cref="NotSupportedException">The source is a row, a table, a reader, or declared as <see cref="object"/>.</exception>
    public static void AssertMapped()
    {
        if (UnmappedMembers.Count > 0)
        {
            throw new InvalidOperationException(
                $"{typeof(TSource).Name} does not fill these members of {typeof(TTarget).Name}: "
                + $"{string.Join(", ", UnmappedMembers)}. Give them a source, or Ignore them.");
        }
    }

    /// <summary>
    /// Creates a <typeparamref name="TTarget"/> from <paramref name="source"/>.
    /// A null source gives the target type's default.
    /// </summary>
    /// <exception cref="InvalidOperationException">The target cannot be built from the source.</exception>
    public static TTarget Map(TSource source) => Compiled(source);

    /// <summary>
    /// Sets the members of an existing <paramref name="target"/> from
    /// <paramref name="source"/>, and returns the target.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The target is not an object, or the source is not one.</exception>
    public static TTarget Map(TSource source, TTarget target)
    {
        if (target is null)
        {
            throw new ArgumentNullException(nameof(target));
        }

        (_fill ?? CompileFill())(source, target);
        return target;
    }

    private static Action<TSource, TTarget> CompileFill()
    {
        lock (Gate)
        {
            return _fill ??= Routes.Fill<TSource, TTarget>()
                ?? PlanEmitter.Fill<TSource, TTarget>(MapSources.For(typeof(TSource)), _options);
        }
    }

    /// <summary>Creates a <typeparamref name="TTarget"/> from each of <paramref name="sources"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    public static List<TTarget> MapAll(IEnumerable<TSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return CollectionMaps.MapMany<TSource, TTarget>(sources);
    }

    /// <summary>
    /// Makes the calls that follow with a value for the functions that need
    /// more than the source: those set with
    /// <see cref="MapConfiguration{TSource, TTarget}.Set{TContext, TMember}"/> and the
    /// conversions added with <see cref="MapperConversions.Add{TFrom, TContext, TTo}"/>.
    /// The value is in force until the call returns, for this pair and every
    /// pair and conversion it reaches. A null value is no value.
    /// </summary>
    /// <param name="context">What differs from call to call: lookups, a tenant, a clock.</param>
    public static MapperCall<TSource, TTarget> With<TContext>(TContext context) => new(context);

    /// <summary>
    /// Sets how particular target members are filled. Replaces any earlier
    /// configuration of the pair. Call it once, at start-up, before mapping:
    /// it is not safe while other threads map the pair, and a method taken
    /// from <see cref="Compiled"/> earlier keeps the earlier configuration.
    /// </summary>
    /// <exception cref="NotSupportedException">The source is a row, a table, a reader, or declared as <see cref="object"/>.</exception>
    public static void Configure(Action<MapConfiguration<TSource, TTarget>> configure)
    {
        RequireOwnMethod();
        MapOptions options = new();
        configure(new MapConfiguration<TSource, TTarget>(options));
        _options = options;
        _create = null;
        _fill = null;
        _fold = null;
        _projection = null;
        _unmapped = null;
    }

    /// <summary>
    /// Configuration, projection and the list of unmapped members belong to
    /// a method the engine compiles for the pair. A source whose shape is only
    /// known when one is mapped has no such method.
    /// </summary>
    private static void RequireOwnMethod()
    {
        if (Routes.One<TSource, TTarget>() != null)
        {
            throw new NotSupportedException(
                $"What a {typeof(TSource).Name} holds is only known when one is mapped, so Mapper<{typeof(TSource).Name}, "
                + $"{typeof(TTarget).Name}> has no method of its own to configure, project or inspect.");
        }
    }
}
