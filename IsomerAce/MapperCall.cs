namespace IsomerAce;

/// <summary>
/// A call of <see cref="Mapper{TSource, TTarget}"/> made with a value for the
/// functions that need more than the source: those set with
/// <see cref="MapConfiguration{TSource, TTarget}.Set{TContext, TMember}"/> and
/// the conversions added with <see cref="MapperConversions.Add{TFrom, TContext, TTo}"/>.
/// Get one from <see cref="Mapper{TSource, TTarget}.With"/>.
/// </summary>
/// <remarks>
/// The value is in force from the start of the method to its return, on the
/// calling thread, for every pair, conversion and function the call reaches:
/// nested members and elements too. A mapping call made inside, without a value
/// of its own, keeps it; one with its own value replaces it until that call
/// returns. Nothing here is lazy: no method gives a result that is read later.
/// </remarks>
/// <typeparam name="TSource">The type mapped from.</typeparam>
/// <typeparam name="TTarget">The type mapped to.</typeparam>
public readonly struct MapperCall<TSource, TTarget>
{
    private readonly object? _context;

    internal MapperCall(object? context) => _context = context;

    /// <summary>As <see cref="Mapper{TSource, TTarget}.Map(TSource)"/>, with the value of this call.</summary>
    /// <exception cref="InvalidOperationException">The target cannot be built from the source, or a function needs a value this call does not have.</exception>
    public TTarget Map(TSource source)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TSource, TTarget>.Map(source);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TSource, TTarget}.Map(TSource, TTarget)"/>, with the value of this call.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The target is not an object, or the source is not one, or a function needs a value this call does not have.</exception>
    public TTarget Map(TSource source, TTarget target)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TSource, TTarget>.Map(source, target);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TSource, TTarget}.MapAll"/>, with the value of this call.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    public List<TTarget> MapAll(IEnumerable<TSource> sources)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TSource, TTarget>.MapAll(sources);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }
}

/// <summary>
/// A call of <see cref="Mapper{TTarget}"/> made with a value for the functions
/// that need more than the source. Get one from <see cref="Mapper{TTarget}.With"/>;
/// the value holds as described for <see cref="MapperCall{TSource, TTarget}"/>.
/// </summary>
/// <typeparam name="TTarget">The type mapped to.</typeparam>
public readonly struct MapperCall<TTarget>
{
    private readonly object? _context;

    internal MapperCall(object? context) => _context = context;

    /// <summary>As <see cref="Mapper{TTarget}.Map{TSource}(TSource)"/>, with the value of this call.</summary>
    /// <exception cref="InvalidOperationException">As for <see cref="Mapper{TTarget}.Map{TSource}(TSource)"/>, or a function needs a value this call does not have.</exception>
    public TTarget Map<TSource>(TSource source)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TTarget>.Map(source);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TTarget}.Map(object)"/>, with the value of this call.</summary>
    /// <exception cref="InvalidOperationException">As for <see cref="Mapper{TTarget}.Map{TSource}(TSource)"/>, or a function needs a value this call does not have.</exception>
    public TTarget Map(object? source)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TTarget>.Map(source);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TTarget}.Map{TSource}(TSource, TTarget)"/>, with the value of this call.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="Mapper{TTarget}.Map{TSource}(TSource, TTarget)"/>, or a function needs a value this call does not have.</exception>
    public TTarget Map<TSource>(TSource source, TTarget target)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TTarget>.Map(source, target);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TTarget}.Map(object, TTarget)"/>, with the value of this call.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="Mapper{TTarget}.Map{TSource}(TSource, TTarget)"/>, or a function needs a value this call does not have.</exception>
    public TTarget Map(object? source, TTarget target)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TTarget>.Map(source, target);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TTarget}.MapAll{TSource}"/>, with the value of this call.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a function needs a value this call does not have.</exception>
    public List<TTarget> MapAll<TSource>(TSource sources)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TTarget>.MapAll(sources);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }

    /// <summary>As <see cref="Mapper{TTarget}.MapAll(object)"/>, with the value of this call.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a function needs a value this call does not have.</exception>
    public List<TTarget> MapAll(object sources)
    {
        object? outer = CallValue.Enter(_context);

        try
        {
            return Mapper<TTarget>.MapAll(sources);
        }
        finally
        {
            CallValue.Exit(outer);
        }
    }
}
