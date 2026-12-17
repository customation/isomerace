namespace Customation.IsomerAce;

/// <summary>
/// The sources used wherever an item of their type is met: what a
/// <see cref="Source{TItem}"/> written by a caller is registered with.
/// </summary>
public static class MapperSources
{
    /// <summary>
    /// From now on a <typeparamref name="TItem"/> is read through
    /// <paramref name="source"/>: in <c>Mapper&lt;TTarget&gt;.Map(item)</c> and
    /// <c>MapAll(items)</c>, in <see cref="Mapper{TSource, TTarget}"/>, in a
    /// member of type <typeparamref name="TItem"/> of an object being mapped, and
    /// in collections of <typeparamref name="TItem"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A source is registered for exactly <typeparamref name="TItem"/>, not for
    /// classes derived from it. A registered type is one item, also when it is a
    /// sequence or a dictionary: its values are what the source says they are.
    /// </para>
    /// <para>
    /// The last registration wins. A method that was compiled already keeps the
    /// source it was made with, and a <see cref="Mapper{TSource, TTarget}"/> reads
    /// the registry when its method is first compiled, so register at start-up,
    /// before anything is mapped.
    /// </para>
    /// </remarks>
    /// <param name="source">The source to read items of <typeparamref name="TItem"/> with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="TItem"/> is <see cref="object"/>, which is mapped as the class it turns out to be.</exception>
    public static void Add<TItem>(Source<TItem> source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (typeof(TItem) == typeof(object))
        {
            throw new ArgumentException("An object is mapped as the class it is, so no source can be registered for object.", nameof(source));
        }

        MapSources.Register(typeof(TItem), () => source.Begin(new CompileScope()));
    }
}
