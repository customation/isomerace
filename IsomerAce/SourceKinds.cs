namespace IsomerAce;

/// <summary>
/// A kind of source whose type does not say what it holds: what a row has
/// depends on its table, what a reader has on the result it is on. Such a
/// source brings its own way of finding the compiled method for the shape in
/// front of it. A source whose type says everything (a class, a dictionary)
/// needs no kind: the engine compiles one method for the pair of types.
/// </summary>
/// <remarks>
/// This is how a layer outside the engine, such as the database layer, makes
/// its sources usable through <see cref="Mapper{TTarget}"/> without the
/// engine knowing about it.
/// </remarks>
internal abstract class SourceKind
{
    /// <summary>What a source of this kind is called in a message: "a DataRow".</summary>
    public abstract string Name { get; }

    /// <summary>Whether sources declared as <paramref name="sourceType"/> are of this kind.</summary>
    public abstract bool Handles(Type sourceType);

    /// <summary>
    /// Maps the one item the source is, or is on. The shape is looked up on
    /// each call. Null for a source that only holds many items.
    /// </summary>
    public abstract Func<TSource, TTarget>? One<TSource, TTarget>();

    /// <summary>
    /// Sets the members of an existing target from the one item the source
    /// is, or is on. Null for a source that only holds many items.
    /// </summary>
    public abstract Action<TSource, TTarget>? Fill<TSource, TTarget>();

    /// <summary>Maps every item the source holds. Null for a source that is one item.</summary>
    public virtual Func<TSource, List<TTarget>>? Many<TSource, TTarget>() => null;

    /// <summary>
    /// As <see cref="Many"/>, reading without blocking. Null for a source that
    /// holds its items in memory, which <see cref="Many"/> maps.
    /// </summary>
    public virtual Func<TSource, CancellationToken, Task<List<TTarget>>>? ManyAsync<TSource, TTarget>() => null;

    /// <summary>
    /// Maps every item the source holds as it is read, handing each target out
    /// as soon as the items that belong to it have passed. Null for a source that
    /// is one item, and for one whose items <see cref="Many"/> maps all at once.
    /// </summary>
    public virtual Func<TSource, IEnumerable<TTarget>>? Stream<TSource, TTarget>() => null;

    /// <summary>
    /// As <see cref="Stream"/>, reading without blocking. Null for a source that
    /// holds its items in memory, which <see cref="Stream"/> hands out.
    /// </summary>
    public virtual Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>>? StreamAsync<TSource, TTarget>() => null;

    /// <summary>
    /// The method for the shape <paramref name="sample"/> has, for callers
    /// that map many items of one shape and want to look it up once.
    /// </summary>
    public abstract Func<TSource, TTarget> For<TSource, TTarget>(TSource sample);

    /// <summary>
    /// As <see cref="One"/>, for the length of one call that maps a sequence
    /// of such sources. A kind whose sources mostly share a shape overrides it
    /// to remember the last shape, which <see cref="One"/> cannot do: there a
    /// shape may have changed between calls.
    /// </summary>
    public virtual Func<TSource, TTarget>? Session<TSource, TTarget>() => One<TSource, TTarget>();

    /// <summary>
    /// Maps a sequence of sources of this kind as a whole, for a target that
    /// may collect from several of them; null to have each mapped on its own.
    /// The sequence may be declared as objects; it is then looked at first,
    /// so it must be one that can be read twice.
    /// </summary>
    public virtual List<TTarget>? Together<TSource, TTarget>(IEnumerable<TSource> sources) => null;

    /// <summary>
    /// As <see cref="Together"/>, handing the targets out as the sources are read, for a
    /// target that may collect from several of them; null to have each mapped on its own.
    /// A sequence declared as objects is looked at first, as for <see cref="Together"/>.
    /// </summary>
    public virtual IEnumerable<TTarget>? StreamTogether<TSource, TTarget>(IEnumerable<TSource> sources) => null;

    /// <summary>
    /// Writes the one item the source is, or is on, to a target's writer. The
    /// shape is looked up on each call, in what the target keeps for its
    /// shapes. Null for a source that only holds many items.
    /// </summary>
    /// <remarks>
    /// The last argument of this and of the other methods that write one item is how many objects,
    /// collections and dictionaries the item is inside, as for a compiled method: an item can be an
    /// element of a collection that is written. What starts a write gives 0.
    /// </remarks>
    public abstract Action<TSource, TWriter, int>? WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table);

    /// <summary>
    /// Writes every item the source holds, as a collection without a name,
    /// and gives how many there were. Null for a source that is one item.
    /// </summary>
    public virtual Func<TSource, TWriter, long>? WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => null;

    /// <summary>
    /// As <see cref="WriteMany"/>, with a call of the output's <c>Written</c> after each item, so that what is
    /// written can be sent on between them; a source that can be read without blocking is. Null for a source
    /// that is one item.
    /// </summary>
    public virtual WriteAwaited<TSource, TWriter>? WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => null;

    /// <summary>
    /// The method that writes sources of the shape <paramref name="sample"/> has, to look up once, with
    /// the form of it that starts a write.
    /// </summary>
    public abstract WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample);

    /// <summary>
    /// As <see cref="WriteOne"/>, for the length of one call that writes a
    /// sequence of such sources: a kind whose sources mostly share a shape
    /// overrides it to remember the last shape.
    /// </summary>
    public virtual Action<TSource, TWriter, int>? WriteSession<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        => WriteOne<TSource, TWriter, TName>(table);

    /// <summary>Whether <paramref name="source"/> says what it holds, which rows without a table do not.</summary>
    public virtual bool HasShape(object source) => true;

    /// <summary>What is written for the shape <paramref name="sample"/> has: for a source that holds many, for each of its items.</summary>
    public abstract WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample);
}

/// <summary>Writes every item a source holds, as a collection without a name, and gives how many there were.</summary>
/// <param name="items">The source.</param>
/// <param name="writer">What is written to.</param>
/// <param name="written">Called after each item: the output sends on what the writer holds.</param>
/// <param name="cancellationToken">Stops the writing between items.</param>
internal delegate Task<long> WriteAwaited<in TSource, TWriter>(
    TSource items, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken);

/// <summary>The source kinds there are. Filled when the library loads.</summary>
internal static class SourceKinds
{
    private static readonly Lock Gate = new();
    // The kinds of the engine's own: inputs, and the items of a source that is not registered.
    private static volatile SourceKind[] _kinds = [new InputKind(), new SourceItemKind(), new SourceItemsKind()];

    public static void Add(SourceKind kind)
    {
        lock (Gate)
        {
            _kinds = [.. _kinds, kind];
        }
    }

    /// <summary>The kind that sources declared as <paramref name="sourceType"/> are of, or null for plain objects.</summary>
    public static SourceKind? Find(Type sourceType)
    {
        if (MapSources.IsRegistered(sourceType))
        {
            return null;
        }

        foreach (SourceKind kind in _kinds)
        {
            if (kind.Handles(sourceType))
            {
                return kind;
            }
        }

        return null;
    }
}
