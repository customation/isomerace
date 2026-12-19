namespace IsomerAce;

/// <summary>
/// Makes a <typeparamref name="TTarget"/> from whatever it is given: an
/// object, a dictionary, a row, a reader. The method that does it is compiled
/// on first use, for the shapes involved.
/// </summary>
/// <remarks>
/// <para>
/// <typeparamref name="TTarget"/> can be a single value (<c>int</c>,
/// <c>string</c>, an enum, ...); a tuple; a collection;
/// <c>Dictionary&lt;string, object?&gt;</c> or <c>dynamic</c>, which take every
/// column of a row by name; or an object. An object is built through its
/// parameterless constructor, or else through the constructor whose
/// parameters the source can fill (a record). Then its public properties and
/// fields are set. Each takes the source's value named by a
/// <see cref="SourceNameAttribute"/> or <c>[Column]</c>, else the value with
/// its own name; case and underscores do not matter.
/// <see cref="Mapper{TSource, TTarget}"/> describes paths, conversions and
/// nested objects.
/// </para>
/// <para>
/// The source type is taken from the argument as it is declared, so
/// <c>Mapper&lt;OrderDto&gt;.Map(order)</c> is
/// <c>Mapper&lt;Order, OrderDto&gt;.Map(order)</c>: the same compiled method,
/// found without a lookup, reading the members of <c>Order</c> even when the
/// object is of a derived class. A pair of types is configured on the form
/// that names both, and the configuration holds here for that declared pair.
/// A source declared as <see cref="object"/> is mapped as what it really is,
/// which costs a lookup per call; cast to <see cref="object"/> to map an
/// object by its own class where it is declared as a base class.
/// </para>
/// <para>
/// A row, a table or a reader does not say in its type what it holds: its
/// columns do. For those a method is compiled per result shape (column names
/// and types, in order) and reused. A single value is read from the first
/// column and a tuple by column position. A member that is an object and has
/// no column of its own is built from the columns named with its name in
/// front. Members without a column are left alone, and so are members whose
/// column is null. Reading a reader with <c>await</c> is
/// <c>Mapper&lt;T&gt;.MapAllAsync(reader)</c>, which the namespace
/// <c>IsomerAce.Data</c> adds.
/// </para>
/// <para>
/// A member that is a collection of objects is collected from rows: each row
/// gives one element, built from the columns named with the member's name in
/// front, and rows with the same key are one object. So the rows of a join
/// become orders that each hold their lines (<see cref="MapAll{TSource}"/>).
/// The key is the members marked <c>[Key]</c>, else the member named Id, else
/// the class name followed by Id. It is the element's key among the columns
/// (LinesId) that makes the member a collection; other columns that start
/// with its name do not. The rows of one object need not come
/// together. One row mapped on its own gives the object with the one element
/// that row holds. A list of flat objects, or of dictionaries with the same
/// keys, is folded the same way.
/// </para>
/// </remarks>
public static class Mapper<TTarget>
{
    /// <summary>
    /// Creates a <typeparamref name="TTarget"/> from <paramref name="source"/>.
    /// A null source gives the target type's default. For a reader, the
    /// target comes from the row it is on; the reader's columns are checked on
    /// each call, so in a loop take the method from <see cref="For{TSource}"/> once.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The source holds many items (a table, a list mapped onto an object), or
    /// the target cannot be built from it.
    /// </exception>
    public static TTarget Map<TSource>(TSource source) => Mapper<TSource, TTarget>.Map(source);

    /// <summary>
    /// Creates a <typeparamref name="TTarget"/> from a source whose type is
    /// known only at run time. Null gives the target type's default.
    /// </summary>
    /// <exception cref="InvalidOperationException">As for <see cref="Map{TSource}(TSource)"/>.</exception>
    public static TTarget Map(object? source)
        => source is null ? default! : RuntimeRoutes<TTarget>.For(source.GetType()).One(source);

    /// <summary>
    /// Sets the members of an existing <paramref name="target"/> from
    /// <paramref name="source"/>, and returns the target. From a row, or the
    /// row a reader is on, a member whose column is null or absent is left
    /// as it is, and a nested object the target already holds is filled in place.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source holds many items, or the target is not an object with members.</exception>
    public static TTarget Map<TSource>(TSource source, TTarget target)
        => Mapper<TSource, TTarget>.Map(source, target);

    /// <summary>
    /// As <see cref="Map{TSource}(TSource, TTarget)"/>, for a source whose
    /// type is known only at run time. A null source leaves the target as it is.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source holds many items, or the target is not an object with members.</exception>
    public static TTarget Map(object? source, TTarget target)
    {
        if (target is null)
        {
            throw new ArgumentNullException(nameof(target));
        }

        return source is null ? target : RuntimeRoutes<TTarget>.For(source.GetType()).Fill(source, target);
    }

    /// <summary>
    /// Creates a <typeparamref name="TTarget"/> from each item
    /// <paramref name="sources"/> holds: the elements of a sequence, the rows
    /// of a table, the remaining rows of a reader. Where the target collects
    /// from them, items with the same key give one object.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item (an object, a dictionary, a row).</exception>
    public static List<TTarget> MapAll<TSource>(TSource sources) => RouteMany<TSource, TTarget>.Many(sources);

    /// <summary>As <see cref="MapAll{TSource}"/>, for a source whose type is known only at run time.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item.</exception>
    public static List<TTarget> MapAll(object sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        return RuntimeRoutes<TTarget>.For(sources.GetType()).Many(sources);
    }

    /// <summary>
    /// Makes the calls that follow with a value for the functions that need
    /// more than the source: those set with
    /// <see cref="MapConfiguration{TSource, TTarget}.Set{TContext, TMember}"/> and the
    /// conversions added with <see cref="MapperConversions.Add{TFrom, TContext, TTo}"/>.
    /// The value is in force until the call returns, for every pair and
    /// conversion it reaches. A null value is no value. Offered for the methods
    /// that map at once; <see cref="For{TSource}"/> and the asynchronous ones of
    /// <c>IsomerAce.Data</c> give a method or a task that runs later, and take no value.
    /// </summary>
    /// <param name="context">What differs from call to call: lookups, a tenant, a clock.</param>
    public static MapperCall<TTarget> With<TContext>(TContext context) => new(context);

    /// <summary>
    /// The method that maps sources of the same shape as <paramref name="source"/>,
    /// to look up once before a loop. <paramref name="source"/> is a sample:
    /// for a reader the method holds for the result the reader is on, for a
    /// row for the rows of its table, and for an object or dictionary it is
    /// <see cref="Mapper{TSource, TTarget}.Compiled"/>. The method takes the
    /// type <paramref name="source"/> is declared as.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The source is a table or its rows. For a list mapped onto an object the
    /// method is returned, and throws when called.
    /// </exception>
    public static Func<TSource, TTarget> For<TSource>(TSource source)
        => Route<TSource, TTarget>.Kind is SourceKind kind
            ? kind.For<TSource, TTarget>(source)
            : Mapper<TSource, TTarget>.Compiled;

    /// <summary>
    /// As <see cref="For{TSource}"/>, for a source whose type is known only
    /// at run time. The method takes sources of that same class.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public static Func<object, TTarget> For(object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return RuntimeRoutes<TTarget>.For(source.GetType()).Bind(source);
    }
}
