namespace IsomerAce;

/// <summary>
/// A call of <see cref="Mapper{TTarget}"/> made with a value for the
/// functions that need more than the source: those set with
/// <see cref="MapConfiguration{TSource, TTarget}.Set{TContext, TMember}"/> and
/// the conversions added with <see cref="Mapper.AddConversion{TFrom, TContext, TTo}"/>.
/// Get one from <see cref="Mapper{TTarget}.With"/>.
/// </summary>
/// <remarks>
/// The value is in force from the start of the method to its return, on the
/// calling thread, for every pair, conversion and function the call reaches:
/// nested members and elements too. A mapping call made inside, without a value
/// of its own, keeps it; one with its own value replaces it until that call
/// returns. Nothing here is lazy: no method gives a result that is read later.
/// </remarks>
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
}
