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
/// <c>Mapper&lt;OrderDto&gt;.Map(order)</c> uses the method compiled for the
/// pair <c>Order</c> to <c>OrderDto</c>, found without a lookup, reading the
/// members of <c>Order</c> even when the object is of a derived class. A pair
/// of types is configured with <see cref="Mapper{TSource, TTarget}.Configure"/>,
/// and the configuration holds here for that declared pair. A source declared
/// as <see cref="object"/> is mapped as what it really is, which costs a lookup
/// per call; cast to <see cref="object"/> to map an object by its own class
/// where it is declared as a base class.
/// </para>
/// <para>
/// An input is data with what reads it: <c>Json.From(text)</c>,
/// <c>Csv.File(path)</c>, <c>source.Items(items)</c>. It is opened when it is
/// read and closed when that is done. Mapping is here and on <see cref="Mapper"/>;
/// a database is read through the extension methods of the connection.
/// </para>
/// <para>
/// A row, a table or a reader does not say in its type what it holds: its
/// columns do. For those a method is compiled per result shape (column names
/// and types, in order) and reused. A single value is read from the first
/// column and a tuple by column position. A member that is an object and has
/// no column of its own is built from the columns named with its name in
/// front. Members without a column are left alone, and so are members whose
/// column is null. Reading a reader with <c>await</c> is
/// <see cref="MapAllAsync{TSource}"/>.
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
    /// For an input, the one object its data holds: the root of a JSON document,
    /// the first row of a CSV file.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The source holds many items (a table, a list mapped onto an object), or
    /// the target cannot be built from it.
    /// </exception>
    public static TTarget Map<TSource>(TSource source) => Mapper<TSource, TTarget>.Map(source);

    /// <summary>
    /// Sets the members of an existing <paramref name="target"/> from
    /// <paramref name="source"/>, and returns the target. From a row, or the
    /// row a reader is on, a member whose column is null or absent is left
    /// as it is, and a nested object the target already holds is filled in place.
    /// A null source leaves the target as it is.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The source holds many items or is an input, or the target is not an object with members.
    /// </exception>
    public static TTarget Map<TSource>(TSource source, TTarget target)
        => Mapper<TSource, TTarget>.Map(source, target);

    /// <summary>
    /// Creates a <typeparamref name="TTarget"/> from each item
    /// <paramref name="sources"/> holds: the elements of a sequence, the rows
    /// of a table, the remaining rows of a reader, the items of an input. Where
    /// the target collects from them, items with the same key give one object,
    /// in any order.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The source is one item (an object, a dictionary, a row), or an <see cref="IAsyncEnumerable{T}"/>,
    /// whose items <see cref="StreamAsync{TSource}"/> hands out.
    /// </exception>
    public static List<TTarget> MapAll<TSource>(TSource sources)
        => sources is null ? throw new ArgumentNullException(nameof(sources)) : RouteMany<TSource, TTarget>.Many(sources);

    /// <summary>
    /// As <see cref="MapAll{TSource}"/>, awaiting the reads: the remaining rows of a
    /// reader, the items of an input. A source that holds its items in memory is
    /// mapped as <see cref="MapAll{TSource}"/> maps it.
    /// </summary>
    /// <param name="sources">The reader, the input, or the items.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The source is one item, or an <see cref="IAsyncEnumerable{T}"/>, whose items
    /// <see cref="StreamAsync{TSource}"/> hands out.
    /// </exception>
    public static Task<List<TTarget>> MapAllAsync<TSource>(TSource sources, CancellationToken cancellationToken = default)
        => sources is null
            ? throw new ArgumentNullException(nameof(sources))
            : RouteManyAsync<TSource, TTarget>.Many(sources, cancellationToken);

    /// <summary>
    /// As <see cref="MapAll{TSource}"/>, handing each target out as soon as the
    /// items that belong to it have passed: the rows of a reader, the elements of
    /// a sequence, the items of an input. Where the target collects from them, the
    /// items are folded as they come; the items of one target must come together.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A target is handed out when the items of the next one begin, and the
    /// last when the items end. The target being made is held, and where targets
    /// are folded, the key of each target handed out, so that none is handed out
    /// twice: memory grows by one key per target, not by the targets. Where each
    /// item is one target, nothing is kept. The items of one target may come in any
    /// order among themselves, and the targets need not be in order of their keys.
    /// Rows of a <see cref="System.Data.DataRow"/> sequence are folded as the rows of
    /// their table are; a row of another table begins anew, as in <see cref="MapAll{TSource}"/>.
    /// </para>
    /// <para>
    /// A reader or a sequence that is handed in stays the caller's: it is read,
    /// not closed. An input is opened at the first <c>MoveNext</c>, and closed
    /// when the enumeration ends or is left.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The source is one item, an <see cref="IAsyncEnumerable{T}"/> (which
    /// <see cref="StreamAsync{TSource}"/> reads), or the target cannot be built from it; or, when
    /// enumerating, the items of a folded target do not come together: its key
    /// came again after the target was handed out. That is thrown at that item,
    /// after the targets before it.
    /// </exception>
    public static IEnumerable<TTarget> Stream<TSource>(TSource sources)
        => sources is null ? throw new ArgumentNullException(nameof(sources)) : RouteStream<TSource, TTarget>.Stream(sources);

    /// <summary>
    /// As <see cref="Stream{TSource}"/>, awaiting the reads: the rows of a
    /// reader, the items of an <see cref="IAsyncEnumerable{T}"/>, the items of an
    /// input, which is never read synchronously where it can be read without
    /// blocking. A source that holds its items in memory is handed out as
    /// <see cref="Stream{TSource}"/> hands it out.
    /// </summary>
    /// <param name="sources">The reader, the sequence or the input.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/> is null.</exception>
    /// <exception cref="InvalidOperationException">As for <see cref="Stream{TSource}"/>.</exception>
    public static IAsyncEnumerable<TTarget> StreamAsync<TSource>(TSource sources, CancellationToken cancellationToken = default)
        => sources is null
            ? throw new ArgumentNullException(nameof(sources))
            : RouteStreamAsync<TSource, TTarget>.Stream(sources, cancellationToken);

    /// <summary>
    /// The compiled method that maps a <typeparamref name="TSource"/>, to look up
    /// once before a loop: it maps as <see cref="Map{TSource}(TSource)"/> does.
    /// Without a sample it is the method of the pair, which for a reader or a row
    /// looks the columns up on each call. With a sample it is the method for
    /// sources of the same shape: for a reader the result the reader is on, for a
    /// row the rows of its table, and for an object declared as <see cref="object"/>,
    /// objects of the class the sample has. An object declared as its class or a
    /// base class has the method of the pair whatever the sample.
    /// </summary>
    /// <param name="sample">A source of the shape that is mapped; nothing to take the method of the pair.</param>
    /// <exception cref="InvalidOperationException">
    /// A sample is given, and it is a table or its rows. For a list mapped onto an object, and
    /// for a table without a sample, the method is returned, and throws when called.
    /// </exception>
    public static Func<TSource, TTarget> For<TSource>(TSource sample = default!)
    {
        if (sample is null)
        {
            return Mapper<TSource, TTarget>.Compiled;
        }

        if (Route<TSource, TTarget>.Kind is SourceKind kind)
        {
            return kind.For<TSource, TTarget>(sample);
        }

        // An object declared as an object is mapped as its class, as Map maps it: the method takes objects of that class.
        return typeof(TSource) == typeof(object) && sample.GetType() != typeof(object)
            ? (Func<TSource, TTarget>)(object)RuntimeRoutes<TTarget>.For(sample.GetType()).Bind(sample)
            : Mapper<TSource, TTarget>.Compiled;
    }

    /// <summary>
    /// Makes the calls that follow with a value for the functions that need
    /// more than the source: those set with
    /// <see cref="MapConfiguration{TSource, TTarget}.Set{TContext, TMember}"/> and the
    /// conversions added with <see cref="Mapper.AddConversion{TFrom, TContext, TTo}"/>.
    /// The value is in force until the call returns, for every pair and
    /// conversion it reaches. A null value is no value. Offered for the methods
    /// that map at once; <see cref="For{TSource}"/>, <see cref="Stream{TSource}"/> and
    /// the asynchronous ones give a method or a result that runs later, and take no value.
    /// </summary>
    /// <param name="context">What differs from call to call: lookups, a tenant, a clock.</param>
    public static MapperCall<TTarget> With<TContext>(TContext context) => new(context);

    /// <summary>A copy of <paramref name="value"/> and of everything it refers to, or null for null.</summary>
    /// <remarks>
    /// <para>
    /// A copy is exact, not a mapping: private fields and the fields of base classes are copied
    /// too, and no constructor, setter or other code of the copied classes runs. A class needs
    /// nothing for it. Two references to one object in the original are two references to one
    /// copy, and a cycle is copied as a cycle. The class of each copy is the class of its
    /// original at run time, whatever <typeparamref name="TTarget"/> says.
    /// </para>
    /// <para>
    /// Passed on as they are, not copied: values with no reference in them (numbers, enums,
    /// dates, <see cref="Guid"/> and structs of only such fields, boxed too), strings, delegates,
    /// reflection objects, objects of a class with a finalizer, tasks, cultures, encodings and
    /// comparers, a few more that the documentation lists, and what <see cref="Mapper.ShareOnCopy{T}"/> names.
    /// <see cref="Dictionary{TKey, TValue}"/> and <see cref="HashSet{T}"/> are built anew with
    /// the copies of their keys; every other collection is copied field by field as any object is.
    /// </para>
    /// <para>
    /// Safe to call from any thread at any time.
    /// </para>
    /// </remarks>
    /// <param name="value">What is copied.</param>
    /// <returns>A graph equal to the original that shares no object with it that can change.</returns>
    /// <exception cref="InvalidOperationException">
    /// A function registered with <see cref="Mapper.CopyWith{T}"/> gave null, or an object of a class that the field,
    /// element or value it is put in cannot hold.
    /// </exception>
    /// <exception cref="NotSupportedException">An object of a class whose fields lie on one another, which cannot be copied field by field.</exception>
    public static TTarget DeepCopy(TTarget value) => value is null ? value : DeepValue<TTarget>.Fit(DeepCopier.Run(value), value);

    /// <summary>
    /// Maps the elements of a query to <typeparamref name="TTarget"/>. A
    /// provider that translates queries gets <see cref="Mapper{TSource, TTarget}.Projection"/>,
    /// and fetches only what the target needs. A query over objects in memory
    /// gets the compiled method.
    /// </summary>
    /// <param name="source">The query.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    public static IQueryable<TTarget> Project<TSource>(IQueryable<TSource> source)
    {
        ArgumentNullException.ThrowIfNull(source);

        return source.Provider is EnumerableQuery
            ? source.Select(item => Mapper<TSource, TTarget>.Map(item))
            : source.Select(Mapper<TSource, TTarget>.Projection);
    }
}

/// <summary>
/// What has no target type: writing what is mapped to an output, a deep copy of
/// what it is handed, and the rules that hold for every mapping, registered once
/// at start-up.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Write{TSource, TResult}"/> and <see cref="WriteAll{TSource, TResult}"/>
/// write to an output: <c>Json.ToText()</c>, <c>Json.To(stream)</c>,
/// <c>target.To(writer)</c>. The type arguments are taken from the arguments.
/// </para>
/// <para>
/// A rule applies to the methods compiled after it is registered: a method
/// compiled before keeps what it was compiled with. Register at start-up,
/// before anything is mapped.
/// </para>
/// </remarks>
public static class Mapper
{
    /// <summary>
    /// Writes one item to <paramref name="output"/>: an object, a dictionary, a
    /// single value, a sequence (as a collection), a <see cref="System.Data.DataRow"/>,
    /// the row a reader is on, an item of a registered source, or
    /// <c>source.Item(item)</c>. An item declared as <see cref="object"/> is
    /// written as the class it is. A null item is the target's null element.
    /// </summary>
    /// <param name="item">The item to write.</param>
    /// <param name="output">Where it goes, and what the call gives back.</param>
    /// <returns>What the output gives back: the text for <c>Json.ToText()</c>, 1 for a stream.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, or a source does not know its values before an item is read.</exception>
    public static TResult Write<TSource, TResult>(TSource item, Output<TResult> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        return OutputCalls<TSource, TResult>.Of(output).One(output, item);
    }

    /// <summary>
    /// Writes every item of a source that holds many to <paramref name="output"/>,
    /// as a collection without a name: a sequence, a <see cref="System.Data.DataTable"/>,
    /// its rows, every remaining row of a reader, <c>source.Items(items)</c>. A
    /// source declared as <see cref="object"/> is written as the class it is.
    /// </summary>
    /// <param name="items">The items to write.</param>
    /// <param name="output">Where they go, and what the call gives back.</param>
    /// <returns>What the output gives back: the text for <c>Json.ToText()</c>, the number of items for a stream.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="output"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    public static TResult WriteAll<TSource, TResult>(TSource items, Output<TResult> output)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        ArgumentNullException.ThrowIfNull(output);
        return OutputCalls<TSource, TResult>.Of(output).Many(output, items);
    }

    /// <summary>
    /// As <see cref="WriteAll{TSource, TResult}"/>, reading without blocking: the
    /// remaining rows of a <see cref="System.Data.Common.DbDataReader"/>, the items
    /// of an <see cref="IAsyncEnumerable{T}"/>. The method that writes an item of an
    /// asynchronous sequence is looked up with the first item (for a type that says
    /// what it holds, before it), so an empty sequence is an empty collection
    /// whatever its type. The output may send what is written on between items:
    /// <c>Json.To(stream)</c> does whenever it has grown to about 16 KB. The elements
    /// of a sequence in memory are written one at a time in the same way; a table or
    /// the items of a source are written whole first, as <see cref="WriteAll{TSource, TResult}"/>
    /// writes them.
    /// </summary>
    /// <param name="items">The reader, on its result before the first row, or the items.</param>
    /// <param name="output">Where they go, and what the call gives back.</param>
    /// <param name="cancellationToken">Stops the writing between items.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="output"/> is null.</exception>
    /// <exception cref="OperationCanceledException">The writing was cancelled; what has been sent stays where it was sent.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    public static Task<TResult> WriteAllAsync<TSource, TResult>(TSource items, Output<TResult> output,
        CancellationToken cancellationToken = default)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        ArgumentNullException.ThrowIfNull(output);
        return OutputCalls<TSource, TResult>.Of(output).ManyAsync(output, items, cancellationToken);
    }

    /// <summary>
    /// Has every <typeparamref name="TItem"/> read through
    /// <paramref name="source"/>: in <c>Mapper&lt;TTarget&gt;.Map(item)</c> and
    /// <c>MapAll(items)</c>, in a member of type <typeparamref name="TItem"/> of an
    /// object being mapped, in collections of <typeparamref name="TItem"/>, and
    /// where one is written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A source is registered for exactly <typeparamref name="TItem"/>, not for
    /// classes derived from it. A registered type is one item, also when it is a
    /// sequence or a dictionary: its values are what the source says they are.
    /// </para>
    /// <para>
    /// The last registration wins. A method that was compiled already keeps the
    /// source it was made with, and the method of a pair reads the registry when
    /// it is first compiled, so register at start-up, before anything is mapped.
    /// </para>
    /// </remarks>
    /// <param name="source">The source to read items of <typeparamref name="TItem"/> with.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="TItem"/> is <see cref="object"/>, which is mapped as the class it turns out to be.</exception>
    public static void AddSource<TItem>(Source<TItem> source)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (typeof(TItem) == typeof(object))
        {
            throw new ArgumentException("An object is mapped as the class it is, so no source can be registered for object.", nameof(source));
        }

        MapSources.Register(typeof(TItem), () => source.Begin(new CompileScope()));
    }

    /// <summary>
    /// Registers how a <typeparamref name="TFrom"/> becomes a <typeparamref name="TTo"/>,
    /// whatever the source: a member of an object, a value of a dictionary, a
    /// column of a result (where <typeparamref name="TFrom"/> is the type the
    /// provider reports for the column). It takes precedence over a built-in
    /// conversion of the same pair, and makes <typeparamref name="TTo"/> a
    /// single value that can be read from one source value.
    /// </summary>
    /// <remarks>
    /// Register at start-up. A method compiled before the registration keeps
    /// what it was compiled with.
    /// </remarks>
    /// <param name="convert">The conversion.</param>
    /// <exception cref="ArgumentNullException"><paramref name="convert"/> is null.</exception>
    public static void AddConversion<TFrom, TTo>(Func<TFrom, TTo> convert)
    {
        ArgumentNullException.ThrowIfNull(convert);
        Conversions.Add(convert);
    }

    /// <summary>
    /// As <see cref="AddConversion{TFrom, TTo}"/>, for a conversion that needs more than the
    /// value: it also gets what the mapping call was made with
    /// (<see cref="Mapper{TTarget}.With"/>), wherever the conversion is
    /// reached from it. A call with no value, or one that is not a
    /// <typeparamref name="TContext"/> (the class itself, a class derived from it,
    /// or an interface it implements), is an error when the conversion is called.
    /// A pair of types has one conversion: this replaces one added without a value, and the other way round.
    /// Only mapping calls made with <c>With</c> have a value: writing through a target, bulk insert and a query have none, and fail on a conversion that asks for one.
    /// </summary>
    /// <remarks>Register at start-up. A method compiled before the registration keeps what it was compiled with.</remarks>
    /// <param name="convert">The conversion.</param>
    /// <exception cref="ArgumentNullException"><paramref name="convert"/> is null.</exception>
    public static void AddConversion<TFrom, TContext, TTo>(Func<TFrom, TContext, TTo> convert)
    {
        ArgumentNullException.ThrowIfNull(convert);
        Conversions.Add(convert);
    }

    /// <summary>
    /// A deep copy of <paramref name="value"/>: <see cref="Mapper{TTarget}.DeepCopy"/>, with the type
    /// taken from the argument.
    /// </summary>
    /// <typeparam name="T">What the value is declared as. The copy is of the class the value has at run time.</typeparam>
    /// <param name="value">What is copied.</param>
    /// <returns>A graph equal to the original that shares no object with it that can change; null for a null.</returns>
    /// <exception cref="InvalidOperationException">
    /// A function registered with <see cref="CopyWith{T}"/> gave null, or an object of a class that the field,
    /// element or value it is put in cannot hold.
    /// </exception>
    /// <exception cref="NotSupportedException">An object of a class whose fields lie on one another, which cannot be copied field by field.</exception>
    public static T DeepCopy<T>(T value) => Mapper<T>.DeepCopy(value);

    /// <summary>
    /// Objects of <typeparamref name="T"/>, of a class derived from it or implementing it, are passed
    /// on as they are by the deep copies made after this call (<see cref="Mapper{TTarget}.DeepCopy"/>):
    /// a logger, a connection, a service held in a field. For a struct, its values are left as they are
    /// wherever they lie.
    /// </summary>
    /// <typeparam name="T">The class, interface or struct to pass on.</typeparam>
    /// <remarks>
    /// The later of two registrations for one type wins, and this replaces a <see cref="CopyWith{T}"/> for it.
    /// Where an object matches more than one registration, the one for its own class or the
    /// nearest base class wins, then the latest of the others (an interface, for example).
    /// Safe to call from any thread at any time.
    /// </remarks>
    public static void ShareOnCopy<T>() => DeepRegistry.Register(typeof(T), null);

    /// <summary>
    /// Objects whose class is <typeparamref name="T"/> or derived from it (or implements it) are copied
    /// by <paramref name="copy"/> in the deep copies made after this call (<see cref="Mapper{TTarget}.DeepCopy"/>).
    /// What it returns is the copy for every reference to that object in the graph. For a struct, its values
    /// are put through the function wherever they lie.
    /// </summary>
    /// <typeparam name="T">The class, interface or struct that the function copies.</typeparam>
    /// <param name="copy">
    /// Makes the copy of one object. It may call <see cref="Mapper{TTarget}.DeepCopy"/>, which makes a copy of its
    /// own; called on an object that this function copies, that copy calls the function again, without end.
    /// </param>
    /// <remarks>
    /// The copy may be of another class than the original. A copy that is null, or that the field,
    /// element or value it is put in cannot hold (a field declared as the original's own class, for
    /// example), is an <see cref="InvalidOperationException"/>. The later of two registrations for one
    /// type wins, and this replaces a <see cref="ShareOnCopy{T}"/> for it. Safe to call from any thread at any time.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="copy"/> is null.</exception>
    public static void CopyWith<T>(Func<T, T> copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        DeepRegistry.Register(typeof(T), new DeepUse<T>(copy));
    }
}
