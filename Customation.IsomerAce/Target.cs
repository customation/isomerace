namespace Customation.IsomerAce;

/// <summary>
/// A kind of writer the engine can write items to: says how a value of each
/// type is written, and what begins and ends an object and a collection. The
/// engine does the rest: it reads the values from any source it knows,
/// converts them to the types the puts take, and compiles the method that
/// makes the calls.
/// </summary>
/// <remarks>
/// <para>
/// Derive a class and register what it can write in the constructor
/// (<see cref="Put{T}"/>, <see cref="Item"/>, ...). Make one instance and keep
/// it: it holds the methods it compiled, one for each source type, on first
/// use. A method is compiled for what the source type says it holds, so the
/// values of an item are written in the source's own order, each under the
/// source's own name for it, and nothing but the source decides what is written.
/// </para>
/// <para>
/// A value is written by the first of these rules that applies. It is
/// <em>named</em> where it is a value of an object, and an <em>element</em>
/// where it has no name: the item given to <see cref="Write{TSource}"/>, an
/// element of a collection. "A put for T" is <see cref="Put{T}"/> for a named
/// value and <see cref="PutElement{T}"/> for an element.
/// </para>
/// <list type="number">
/// <item>A put for exactly the value's type, a nullable wrapper removed.</item>
/// <item>A conversion registered with <see cref="MapperConversions"/> from the type to one there is a put for: the first such put in registration order.</item>
/// <item>A value declared as <see cref="object"/> is written as the class it turns out to have, by these rules for that class. <see cref="DBNull"/> is null.</item>
/// <item>A dictionary with string keys is an object whose values are its entries, each key a name.</item>
/// <item>A sequence (an array, a list, a set, anything that is an <c>IEnumerable&lt;T&gt;</c>, but not text) is a collection whose elements are written by these rules.</item>
/// <item>
/// A single value is written by the first put, in the order the puts were
/// registered, for a type that takes it without loss: its own type or one it
/// is assignable to; for an enum its number type; for a number a wider one that
/// holds every value of it; for text, where the engine has a conversion to
/// text (an enum by name, any other value type in the invariant culture).
/// Failing that, a put for <see cref="object"/> gets it boxed. Failing that,
/// the method cannot be compiled. So the order of registration is the
/// target's say: numbers before text makes an enum a number, text first makes
/// it its name. Register <c>Put&lt;string&gt;</c> last unless numbers should be text.
/// </item>
/// <item>Anything else is an object with values of its own.</item>
/// </list>
/// <para>
/// An object is written between <see cref="Item"/> where it has no name and
/// <see cref="Nested"/> where it has one. Without <see cref="Nested"/> an
/// object that is a member of an object is written in its place: its values
/// under the member's name followed by their own (<c>CustomerName</c>), at most
/// four objects deep. Any other object without <see cref="Nested"/> is left out;
/// <see cref="Unwritten{TSource}()"/> says what. A collection is written between
/// <see cref="Collection"/> or <see cref="Items"/>. A missing or null value is
/// <see cref="PutNull"/> or <see cref="PutNullElement"/>, or nothing where there is none.
/// </para>
/// <para>
/// Types are the static types the source declares, except for
/// <see cref="object"/>. A graph with a cycle cannot be written: it fails with
/// an <see cref="InvalidOperationException"/>. <typeparamref name="TWriter"/>
/// should be a class: a struct is passed by value to every put.
/// </para>
/// </remarks>
/// <typeparam name="TWriter">What is written to: a <c>Utf8JsonWriter</c>, a line of a file, a cursor over a dictionary.</typeparam>
/// <typeparam name="TName">What a name is to the puts: the name itself, an encoded name, a tag.</typeparam>
public abstract class Target<TWriter, TName>
{
    private readonly Func<string, TName> _name;
    private readonly WriteTable<TWriter, TName> _table;

    /// <summary>For derived classes.</summary>
    /// <param name="name">
    /// Turns the name of a value (a member, a column, a key) into what the puts
    /// take. Called once per name when a method is compiled, and once per
    /// distinct key of a dictionary.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    protected Target(Func<string, TName> name)
    {
        ArgumentNullException.ThrowIfNull(name);
        _name = name;
        Writes = new TargetWrites<TWriter, TName>();
        _table = new WriteTable<TWriter, TName>(this, null);
    }

    /// <summary>What the target can write.</summary>
    internal TargetWrites<TWriter, TName> Writes { get; }

    /// <summary>A name as the puts take it.</summary>
    internal TName NameOf(string text) => _name(text);

    // ---- what the target can write: call these in the constructor ----

    /// <summary>
    /// How a value of exactly <typeparamref name="T"/> that has a name is
    /// written (a member of an object). A later registration for the same type
    /// replaces the earlier one and keeps its place in the order.
    /// </summary>
    /// <param name="put">Writes the name and the value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void Put<T>(Action<TWriter, TName, T> put)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.AddPut(typeof(T), put);
    }

    /// <summary>
    /// How a named value that is missing or null is written. Without it such a
    /// value is left out.
    /// </summary>
    /// <param name="put">Writes the name of a value that is not there.</param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void PutNull(Action<TWriter, TName> put)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.SetPutNull(put);
    }

    /// <summary>
    /// How a value of exactly <typeparamref name="T"/> without a name is
    /// written: an element of a collection, an item that is one value.
    /// </summary>
    /// <param name="put">Writes the value.</param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void PutElement<T>(Action<TWriter, T> put)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.AddElementPut(typeof(T), put);
    }

    /// <summary>How a null element is written. Without it a null element is left out.</summary>
    /// <param name="put">Writes a null element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void PutNullElement(Action<TWriter> put)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.SetPutNullElement(put);
    }

    /// <summary>
    /// What begins and ends an object without a name: each item, each element
    /// that is an object. Without it nothing is written around its values.
    /// </summary>
    /// <param name="begin">Called before the values.</param>
    /// <param name="end">Called after them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="begin"/> or <paramref name="end"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void Item(Action<TWriter> begin, Action<TWriter> end)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(end);
        Writes.SetItem(begin, end);
    }

    /// <summary>
    /// What begins and ends an object under a name. Without it an object that
    /// is a member of an object is written flat, its values named with the
    /// member's name in front (<c>CustomerName</c>); any other nested object is
    /// left out.
    /// </summary>
    /// <param name="begin">Called with the name before the values.</param>
    /// <param name="end">Called after them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="begin"/> or <paramref name="end"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void Nested(Action<TWriter, TName> begin, Action<TWriter> end)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(end);
        Writes.SetNested(begin, end);
    }

    /// <summary>
    /// What begins and ends a collection under a name. Without it a collection
    /// under a name is left out.
    /// </summary>
    /// <param name="begin">Called with the name before the elements.</param>
    /// <param name="end">Called after them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="begin"/> or <paramref name="end"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void Collection(Action<TWriter, TName> begin, Action<TWriter> end)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(end);
        Writes.SetCollection(begin, end);
    }

    /// <summary>
    /// What begins and ends a collection without a name: what
    /// <see cref="WriteAll{TSource}"/> writes, a sequence given to
    /// <see cref="Write{TSource}"/>, a collection in a collection. Without it
    /// nothing is written around the elements.
    /// </summary>
    /// <param name="begin">Called before the elements.</param>
    /// <param name="end">Called after them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="begin"/> or <paramref name="end"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void Items(Action<TWriter> begin, Action<TWriter> end)
    {
        ArgumentNullException.ThrowIfNull(begin);
        ArgumentNullException.ThrowIfNull(end);
        Writes.SetItems(begin, end);
    }

    // ---- writing ----

    /// <summary>
    /// Writes one item: an object, a dictionary, a single value, a sequence (as
    /// a collection), a <see cref="System.Data.DataRow"/>, the row a reader is
    /// on, or an item of a registered source. An item declared as
    /// <see cref="object"/> is written as the class it is. A null item is
    /// <see cref="PutNullElement"/>.
    /// </summary>
    /// <param name="item">The item to write.</param>
    /// <param name="writer">What to write it to.</param>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, or a source does not know its values before an item is read.</exception>
    public void Write<TSource>(TSource item, TWriter writer) => For<TSource>()(item, writer);

    /// <summary>
    /// Writes every item of a source that holds many, as a collection without a
    /// name: a sequence, a <see cref="System.Data.DataTable"/>, its rows, every
    /// remaining row of a reader. A source declared as <see cref="object"/> is
    /// written as the class it is.
    /// </summary>
    /// <param name="items">The items to write.</param>
    /// <param name="writer">What to write them to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    public void WriteAll<TSource>(TSource items, TWriter writer)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        _table.Many<TSource>()(items, writer);
    }

    /// <summary>
    /// The compiled method <see cref="Write{TSource}"/> uses, for a loop of
    /// one's own. It is the same method each time. For a source whose type
    /// does not say what it holds (a reader, a row) it looks the shape up on
    /// each call; <see cref="For{TSource}(TSource)"/> looks it up once.
    /// </summary>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, a source does not know its values before an item is read, or the source holds many items.</exception>
    public Action<TSource, TWriter> For<TSource>()
        => ((WriterMethod<Action<TSource, TWriter>>)_table.Method(typeof(TSource), named: false)).Method!;

    /// <summary>
    /// The compiled method for the shape <paramref name="sample"/> has, looked
    /// up once. For a type that says what it holds the sample is not looked at
    /// and may be null.
    /// </summary>
    /// <param name="sample">An item of the shape that is written: the reader on its result, a row of its table.</param>
    /// <exception cref="ArgumentNullException">The type does not say what it holds and <paramref name="sample"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, a source does not know its values before an item is read, or the source holds many items.</exception>
    public Action<TSource, TWriter> For<TSource>(TSource sample) => _table.ForSample(sample);

    /// <summary>
    /// The names a written <typeparamref name="TSource"/> gives, in order, as
    /// the source has them (before the name function): a header line. Where an
    /// object is written in the place of a member, its names are there. A
    /// single value or a sequence gives none.
    /// </summary>
    /// <exception cref="InvalidOperationException">What the type holds is only known from an item: use the overload that takes one.</exception>
    public IReadOnlyList<string> Names<TSource>() => PlanOf<TSource>().Names;

    /// <summary>As <see cref="Names{TSource}()"/>, for the shape <paramref name="sample"/> has.</summary>
    /// <param name="sample">An item of the shape that is written.</param>
    public IReadOnlyList<string> Names<TSource>(TSource sample) => _table.PlanOf(sample).Names;

    /// <summary>
    /// What of a <typeparamref name="TSource"/> this target leaves out because
    /// it has no way to write it: <c>Order.Lines</c>, or the name of a column
    /// or key alone.
    /// </summary>
    /// <exception cref="InvalidOperationException">What the type holds is only known from an item: use the overload that takes one.</exception>
    public IReadOnlyList<string> Unwritten<TSource>() => PlanOf<TSource>().Unwritten;

    /// <summary>As <see cref="Unwritten{TSource}()"/>, for the shape <paramref name="sample"/> has.</summary>
    /// <param name="sample">An item of the shape that is written.</param>
    public IReadOnlyList<string> Unwritten<TSource>(TSource sample) => _table.PlanOf(sample).Unwritten;

    private WritePlan PlanOf<TSource>()
        => WriteKinds.IsKind(typeof(TSource))
            ? throw WriteKinds.NeedsItem(typeof(TSource))
            : _table.Method(typeof(TSource), named: false).Plan!;

    /// <summary>The method for items of a source that is not registered, compiled if it is not yet.</summary>
    /// <param name="source">The source the items are read through, here and in the objects of its own item type.</param>
    internal Action<TItem, TWriter> ForSource<TItem>(Source<TItem> source)
    {
        WriteTable<TWriter, TName> table = new(this, (typeof(TItem), () => source.Begin(new CompileScope())));
        return ((WriterMethod<Action<TItem, TWriter>>)table.Method(typeof(TItem), named: false)).Method!;
    }

    /// <summary>Every item through <paramref name="write"/>, as a collection without a name.</summary>
    internal void WriteItems<TItem>(IEnumerable<TItem> items, TWriter writer, Action<TItem, TWriter> write)
    {
        ((Action<TWriter>?)Writes.Items?.Begin)?.Invoke(writer);

        foreach (TItem item in items)
        {
            write(item, writer);
        }

        ((Action<TWriter>?)Writes.Items?.End)?.Invoke(writer);
    }
}
