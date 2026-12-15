namespace Customation.IsomerAce;

/// <summary>Mapping inside queries.</summary>
public static class QueryableExtensions
{
    /// <summary>
    /// Maps the elements of a query to <typeparamref name="TTarget"/>. A
    /// provider that translates queries gets <see cref="Mapper{TSource, TTarget}.Projection"/>,
    /// and fetches only what the target needs. A query over objects in memory
    /// gets the compiled mapper.
    /// </summary>
    public static IQueryable<TTarget> MapTo<TSource, TTarget>(this IQueryable<TSource> source)
        => source.Provider is EnumerableQuery
            ? source.Select(item => Mapper<TSource, TTarget>.Map(item))
            : source.Select(Mapper<TSource, TTarget>.Projection);

    /// <summary>
    /// As <see cref="MapTo{TSource, TTarget}"/>, taking the source type from the query.
    /// </summary>
    public static IQueryable<TTarget> MapTo<TTarget>(this IQueryable source)
        => (IQueryable<TTarget>)typeof(QueryableExtensions)
            .GetMethods()
            .Single(method => method.Name == nameof(MapTo) && method.GetGenericArguments().Length == 2)
            .MakeGenericMethod(source.ElementType, typeof(TTarget))
            .Invoke(null, [source])!;
}
