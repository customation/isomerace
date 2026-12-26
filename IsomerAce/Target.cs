using System.Collections;
using System.Data.Common;
using System.Reflection;

namespace IsomerAce;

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
/// where it has no name: the item given to <see cref="Mapper.Write{TSource, TResult}"/>, an
/// element of a collection. "A put for T" is <see cref="Put{T}"/> for a named
/// value and <see cref="PutElement{T}"/> for an element.
/// </para>
/// <list type="number">
/// <item>A put for exactly the value's type, a nullable wrapper removed.</item>
/// <item>A put that an open <see cref="Put(Func{Type, Delegate?})"/> or <see cref="PutElement(Func{Type, Delegate?})"/> gives for the type: the first registered that gives one. It takes the place of what the engine would do with the type, also for a class or a collection.</item>
/// <item>A conversion registered with <see cref="Mapper.AddConversion{TFrom, TTo}"/> from the type to one there is a put for: the first such put in registration order.</item>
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
/// four objects deep; such a name can be one that another member has too, and both are
/// written. Any other object without <see cref="Nested"/> is left out;
/// <see cref="Unwritten{TSource}()"/> says what. A collection is written between
/// <see cref="Collection"/> or <see cref="Items"/>. A missing or null value is
/// <see cref="PutNull"/> or <see cref="PutNullElement"/>, or nothing where there is none.
/// A member of an object is written when <see cref="Includes"/> says so, under the
/// name <see cref="NameOf(MemberInfo, string)"/> gives.
/// </para>
/// <para>
/// Types are the static types the source declares, except for
/// <see cref="object"/>. A graph with a cycle cannot be written, and neither
/// can one with more objects, collections and dictionaries inside one another
/// than the limit the constructor takes, which is 1,000 unless another is
/// given: it fails with an <see cref="InvalidOperationException"/>.
/// <typeparamref name="TWriter"/> should be a class: a struct is passed by
/// value to every put.
/// </para>
/// </remarks>
/// <typeparam name="TWriter">What is written to: a <c>Utf8JsonWriter</c>, a line of a file, a cursor over a dictionary.</typeparam>
/// <typeparam name="TName">What a name is to the puts: the name itself, an encoded name, a tag.</typeparam>
public abstract class Target<TWriter, TName>
{
    private readonly Func<string, TName> _name;
    private readonly Func<string, TName> _key;
    private readonly WriteTable<TWriter, TName> _table;

    /// <summary>For derived classes.</summary>
    /// <param name="name">
    /// Names what the engine derives from code and schema: the members of an
    /// object, a member written in the place of its object (its flattened
    /// name), the columns of a row or a reader, the names a source of your own
    /// lists. Called once per name when a method is compiled.
    /// </param>
    /// <param name="key">
    /// Names the keys of a dictionary written as an object, which are data.
    /// Called once per distinct key, for up to 1,024 keys in each table of keys the target keeps (the
    /// one for its types, one for each unregistered source of your own, one for each shape of rows
    /// or reader): a key beyond those is named again each time it is written. Null: keys are named by
    /// <paramref name="name"/>.
    /// </param>
    /// <param name="maxDepth">
    /// How many objects, collections and dictionaries may be inside one another in an item that is
    /// written, the item included: 1,000 unless another number is given. A single value is no level,
    /// and neither is the collection that <see cref="Mapper.WriteAll{TSource, TResult}"/> writes around
    /// its items. An item that goes deeper, which a graph with a cycle always does, fails with an
    /// <see cref="InvalidOperationException"/> when the first level beyond the limit is reached, before
    /// anything of that level is written. The number is a constant of the methods the target compiles.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDepth"/> is less than 1.</exception>
    protected Target(Func<string, TName> name, Func<string, TName>? key = null, int maxDepth = WriteGuard.DefaultMaxDepth)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (maxDepth < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth), maxDepth, $"{nameof(maxDepth)} ('{maxDepth}') must be at least 1.");
        }

        _name = name;
        _key = key ?? name;
        MaxDepth = maxDepth;
        TextKeys = (TextKeysAttribute?)Attribute.GetCustomAttribute(GetType(), typeof(TextKeysAttribute), inherit: true);
        Writes = new TargetWrites<TWriter, TName>(GetType());
        _table = new WriteTable<TWriter, TName>(this, null);
    }

    /// <summary>What the target can write.</summary>
    internal TargetWrites<TWriter, TName> Writes { get; }

    /// <summary>
    /// How many objects, collections and dictionaries may be inside one another in an item the target
    /// writes: what every method compiled for the target compares its depth with.
    /// </summary>
    internal int MaxDepth { get; }

    /// <summary>
    /// What the caller can do where a member that is written in the place of its object has the name of another
    /// member, for a target that refuses it because one of the two would be lost to whoever looks the values up by
    /// name. Null for a target that is given both.
    /// </summary>
    internal virtual string? RepeatedNames => null;

    /// <summary>Whether a dictionary whose keys have a text is an object with the texts for names, as one with string keys is.</summary>
    internal bool HasTextKeys => TextKeys != null;

    /// <summary>What names the texts of such keys; null for a target that writes no other keys than strings as names.</summary>
    internal TextKeysAttribute? TextKeys { get; }

    /// <summary>Tells whether two names are one to whoever reads what is written.</summary>
    internal virtual IEqualityComparer<TName> SameName => EqualityComparer<TName>.Default;

    /// <summary>A name as the puts take it, for what the engine derives from code and schema.</summary>
    internal TName DerivedName(string text) => _name(text);

    /// <summary>The name of a dictionary's key as the puts take it.</summary>
    internal TName KeyName(string key) => _key(key);

    /// <summary>Whether a member of an object is written; asked once for each member when a method is compiled.</summary>
    internal bool IsWritten(MemberInfo member) => Includes(member);

    /// <summary>The name a member is written under; asked once for each member when a method is compiled.</summary>
    internal TName MemberName(MemberInfo member, string name) => NameOf(member, name);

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
    /// How a type that has no put of its own is written: asked for a type, it
    /// gives the put for it or null. The mirror of the open conversion of a
    /// <see cref="Source{TItem}"/>.
    /// </summary>
    /// <remarks>
    /// Where a value of type <c>T</c> is to be written under a name and there is
    /// no <see cref="Put{T}"/> for exactly <c>T</c>, each open put is asked for
    /// <c>T</c>, in the order they were registered, once for each type in this
    /// target. The first delegate given is used as <see cref="Put{T}"/> for
    /// <c>T</c> would be. It takes the place of what the engine would do with
    /// <c>T</c> otherwise, also for a class or a collection: a target that
    /// answers for one writes it itself. The type asked for is never a
    /// <see cref="Nullable{T}"/>: a missing value is <see cref="PutNull"/>, and
    /// the underlying type is asked for. Null means the engine goes on by its rules.
    /// </remarks>
    /// <param name="put">Gives an <c>Action&lt;TWriter, TName, T&gt;</c> for the type it is asked for, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// A method has been compiled already. Or, when a type is asked for and the
    /// method is compiled: the delegate given is not exactly an
    /// <c>Action&lt;TWriter, TName, T&gt;</c> (the message names the target, the type and what was given).
    /// </exception>
    protected void Put(Func<Type, Delegate?> put)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.AddOpenPut(put);
    }

    /// <summary>
    /// How a named value that is missing or null is written. Without it such a
    /// value is left out.
    /// </summary>
    /// <param name="put">Writes the name of a value that is not there.</param>
    /// <param name="members">
    /// True: it writes every null that has a name. False: a member, a member
    /// written in the place of its object, and a column of a row, a table or a
    /// reader that holds null are left out, as if there were no
    /// <see cref="PutNull"/>; the put is used only for an entry of a dictionary
    /// whose value is null.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A method has been compiled already.</exception>
    protected void PutNull(Action<TWriter, TName> put, bool members = true)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.SetPutNull(put, members);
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

    /// <summary>
    /// How a type that has no element put of its own is written, as an element:
    /// asked for a type, it gives the put for it or null. The same as
    /// <see cref="Put(Func{Type, Delegate?})"/> for a value without a name.
    /// </summary>
    /// <param name="put">Gives an <c>Action&lt;TWriter, T&gt;</c> for the type it is asked for, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="put"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// A method has been compiled already. Or, when a type is asked for and the
    /// method is compiled: the delegate given is not exactly an
    /// <c>Action&lt;TWriter, T&gt;</c> (the message names the target, the type and what was given).
    /// </exception>
    protected void PutElement(Func<Type, Delegate?> put)
    {
        ArgumentNullException.ThrowIfNull(put);
        Writes.AddOpenElementPut(put);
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
    /// <see cref="Mapper.WriteAll{TSource, TResult}"/> writes, a sequence given to
    /// <see cref="Mapper.Write{TSource, TResult}"/>, a collection in a collection. Without it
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

    // ---- what is written of a member: override these ----

    /// <summary>
    /// Whether a member of an object is written. The default: true. A member
    /// that is not included is not written, is not listed by
    /// <see cref="Unwritten{TSource}()"/> (it is left out on purpose) and is not
    /// listed by <see cref="Names{TSource}()"/>. For an object written in the
    /// place of its member, false for the member leaves out all of it.
    /// </summary>
    /// <remarks>
    /// Asked once for each member when a method is compiled, never for each
    /// item. Rows, columns, the keys of a dictionary and the names a source of
    /// your own lists are not members and are not asked about.
    /// </remarks>
    /// <param name="member">The property or field.</param>
    protected virtual bool Includes(MemberInfo member) => true;

    /// <summary>
    /// The name a member of an object is written under. The default gives
    /// <paramref name="name"/> to the name function the constructor took.
    /// </summary>
    /// <remarks>
    /// Asked once for each member that is written when a method is compiled,
    /// never for each item. <see cref="Names{TSource}()"/> lists the names as
    /// the engine has them, before this.
    /// </remarks>
    /// <param name="member">The property or field.</param>
    /// <param name="name">What the engine would name it: the member's own name, or for a member written in the place of its object the flattened name (<c>CustomerName</c>).</param>
    protected virtual TName NameOf(MemberInfo member, string name) => _name(name);

    // ---- writing ----

    /// <summary>
    /// An output that writes to <paramref name="writer"/>, which stays the caller's: for
    /// <see cref="Mapper.Write{TSource, TResult}"/>, <see cref="Mapper.WriteAll{TSource, TResult}"/> and
    /// <see cref="Mapper.WriteAllAsync{TSource, TResult}"/>, which give back the number of items written.
    /// </summary>
    /// <remarks>
    /// <c>Mapper.Write(item, target.To(writer))</c> writes one item: an object, a dictionary, a single
    /// value, a sequence (as a collection), a <see cref="System.Data.DataRow"/>, the row a reader is on,
    /// an item of a registered source, or <c>source.Item(item)</c>. An item declared as
    /// <see cref="object"/> is written as the class it is, and a null item is <see cref="PutNullElement"/>.
    /// <c>Mapper.WriteAll</c> writes every item of a source that holds many as a collection without a
    /// name: a sequence, a <see cref="System.Data.DataTable"/>, its rows, every remaining row of a reader,
    /// <c>source.Items(items)</c>.
    /// </remarks>
    /// <param name="writer">What to write to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer"/> is null.</exception>
    public Output<long> To(TWriter writer)
    {
        if (writer is null)
        {
            throw new ArgumentNullException(nameof(writer));
        }

        return new TargetOutput<TWriter, TName>(this, writer);
    }

    /// <summary>
    /// The compiled method that writes one <typeparamref name="TSource"/>, for a loop of
    /// one's own. It is the same method each time. For a source whose type
    /// does not say what it holds (a reader, a row) it looks the shape up on
    /// each call; <see cref="For{TSource}(TSource)"/> looks it up once.
    /// </summary>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, a source does not know its values before an item is read, or the source holds many items.</exception>
    public Action<TSource, TWriter> For<TSource>() => _table.Start<TSource>().Top;

    /// <summary>
    /// The compiled method <see cref="For{TSource}()"/> gives, as the engine calls it: with how many
    /// objects, collections and dictionaries the item is inside, which is 0 for what starts a write.
    /// </summary>
    internal Action<TSource, TWriter, int> Method<TSource>()
        => ((WriterMethod<Action<TSource, TWriter, int>>)_table.Method(typeof(TSource), named: false)).Method!;

    /// <summary>
    /// The compiled method that writes a <typeparamref name="TSource"/>, where
    /// the type says what it holds. False where a sample item is needed first
    /// (a row, a record of a reader, an item declared as <see cref="object"/>):
    /// <see cref="For{TSource}(TSource)"/> takes the sample.
    /// </summary>
    /// <param name="write">The method when the result is true; else null.</param>
    /// <returns>True when <paramref name="write"/> is the method <see cref="For{TSource}()"/> gives.</returns>
    /// <exception cref="InvalidOperationException">What <see cref="For{TSource}()"/> throws: a value has no put that takes it, a source does not know its values before an item is read, or the source holds many items.</exception>
    public bool TryFor<TSource>(out Action<TSource, TWriter>? write)
    {
        // A type that cannot be written at all throws here, as it does for For.
        Action<TSource, TWriter> method = For<TSource>();

        if (_table.NeedsSample(typeof(TSource)))
        {
            write = null;
            return false;
        }

        write = method;
        return true;
    }

    /// <summary>
    /// The compiled method for the shape <paramref name="sample"/> has, looked
    /// up once. For a type that says what it holds the sample is not looked at
    /// and may be null.
    /// </summary>
    /// <param name="sample">An item of the shape that is written: the reader on its result, a row of its table.</param>
    /// <exception cref="ArgumentNullException">The type does not say what it holds and <paramref name="sample"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it, a source does not know its values before an item is read, or the source holds many items.</exception>
    public Action<TSource, TWriter> For<TSource>(TSource sample) => _table.ForSample(sample).Top;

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

    /// <summary>The method that writes a <typeparamref name="TSource"/> under a name, as a member of an object is written.</summary>
    internal Action<TSource, TWriter, TName, int> ForNamed<TSource>()
        => ((WriterMethod<Action<TSource, TWriter, TName, int>>)_table.Method(typeof(TSource), named: true)).Method!;

    /// <summary>
    /// The names of the rows <paramref name="item"/> is written as, or null where they are only known when it
    /// is read. For a target whose objects are rows under a header.
    /// </summary>
    internal IReadOnlyList<string>? RowNames<TSource>(TSource item) => item is null ? null : _table.RowNames(item);

    /// <summary>As <see cref="RowNames{TSource}"/>, for each of the items of a source that holds many.</summary>
    /// <exception cref="InvalidOperationException">What the source holds is no sequence of items, or cannot be written.</exception>
    internal IReadOnlyList<string>? RowNamesOfMany<TSource>(TSource items)
    {
        if (items is null)
        {
            return null;
        }

        if (typeof(TSource) == typeof(object))
        {
            return _table.RuntimeOf(items).RowNamesOfMany(items);
        }

        return Routes.NoSequence(typeof(TSource)) is { } refused ? throw refused
            : AsyncWrites<TSource>.Element is { } element ? _table.RowNames(element)
            : RowNames(items);
    }

    /// <summary>The method for items of a source that is not registered, and what it writes: compiled here, and kept by the source.</summary>
    /// <param name="source">The source the items are read through, here and in the objects of its own item type.</param>
    internal SourceWrite<TItem, TWriter> ForSource<TItem>(Source<TItem> source)
    {
        WriterMethod<Action<TItem, TWriter, int>> method = (WriterMethod<Action<TItem, TWriter, int>>)TableOf(source).Method(typeof(TItem), named: false);
        return new SourceWrite<TItem, TWriter>(new WriteStart<TItem, TWriter>(method.Method!), method.Plan!);
    }

    /// <summary>A table of its own for a source that is not registered, so that an item inside an item is read through the same source.</summary>
    private WriteTable<TWriter, TName> TableOf<TItem>(Source<TItem> source) => new(this, (typeof(TItem), () => source.Begin(new CompileScope())));

    /// <summary>Every item through <paramref name="write"/>, each at depth 0, as a collection without a name; how many there were.</summary>
    internal long WriteItems<TItem>(IEnumerable<TItem> items, TWriter writer, Action<TItem, TWriter, int> write)
    {
        _table.BeginItems(writer);
        long count = 0;

        foreach (TItem item in items)
        {
            write(item, writer, 0);
            count++;
        }

        _table.EndItems(writer);
        return count;
    }

    /// <summary>Every item of a source that holds many, as a collection without a name; how many there were.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    internal long WriteMany<TSource>(TSource items, TWriter writer)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        return _table.Many<TSource>()(items, writer);
    }

    /// <summary>
    /// As <see cref="WriteMany{TSource}"/>: the rows of a reader and the items of an asynchronous
    /// sequence are read without blocking, and the items of any source are written one at a time, with
    /// <paramref name="written"/> after each.
    /// </summary>
    internal async Task<long> WriteManyAsync<TSource>(TSource items, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written,
        CancellationToken cancellationToken)
    {
        if (items is null)
        {
            throw new ArgumentNullException(nameof(items));
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (typeof(TSource) == typeof(object))
        {
            return await _table.RuntimeOf(items).AllAsync(items, writer, written, cancellationToken).ConfigureAwait(false);
        }

        if (_table.KindAwaited<TSource>() is { } kind)
        {
            return await kind(items, writer, written, cancellationToken).ConfigureAwait(false);
        }

        if (AsyncWrites<TSource>.Write is { } write)
        {
            return await write(this, items, writer, written, cancellationToken).ConfigureAwait(false);
        }

        // One item, which WriteMany refuses.
        return WriteMany(items, writer);
    }

    /// <summary>
    /// The items of an asynchronous sequence. The method that writes an item is looked up with the first
    /// item (for a type that says what it holds, before it; for items of a kind, such as rows, the kind's
    /// method for the call), so an empty sequence is an empty collection whatever its type.
    /// </summary>
    private Task<long> WriteItemsAsync<T>(IAsyncEnumerable<T> items, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written,
        CancellationToken cancellationToken)
    {
        // A type that says what it holds is compiled now, so that one that cannot be written fails before anything is; any other waits for the first item.
        // An object is written as the class it is, so a sequence of them can hold items of any class.
        Action<T, TWriter, int> known = Method<T>();
        Action<T, TWriter, int>? write = typeof(T) != typeof(object) && _table.NeedsSample(typeof(T)) ? _table.Session<T>() : known;
        return WriteItemsAsync(items, writer, write, written, cancellationToken);
    }

    /// <summary>
    /// Every item through <paramref name="write"/>, each at depth 0, as a collection without a name, with
    /// <paramref name="written"/> after each; how many there were.
    /// </summary>
    /// <param name="items">The items.</param>
    /// <param name="writer">What is written to.</param>
    /// <param name="write">The method that writes an item; null to look it up with the first.</param>
    /// <param name="written">Called after each item.</param>
    /// <param name="cancellationToken">Stops the writing between items.</param>
    internal async Task<long> WriteItemsAsync<T>(IAsyncEnumerable<T> items, TWriter writer, Action<T, TWriter, int>? write,
        Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken)
    {
        _table.BeginItems(writer);
        long count = 0;

        await foreach (T item in items.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            write ??= _table.ForSample(item).Method;
            write(item, writer, 0);
            count++;
            await written(writer, cancellationToken).ConfigureAwait(false);
        }

        _table.EndItems(writer);
        return count;
    }

    /// <summary>How the items of a sequence, asynchronous or in memory, are written one at a time; null for a type that is no sequence.</summary>
    private static class AsyncWrites<TSource>
    {
        /// <summary>What an asynchronous sequence holds; null for a reader and for a type that is no such sequence.</summary>
        public static readonly Type? Element = typeof(DbDataReader).IsAssignableFrom(typeof(TSource))
            ? null
            : typeof(TSource).GetInterfaces().Prepend(typeof(TSource))
                .FirstOrDefault(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
                ?.GetGenericArguments()[0];

        public static readonly Func<Target<TWriter, TName>, TSource, TWriter, Func<TWriter, CancellationToken, ValueTask>, CancellationToken, Task<long>>? Write = Find();

        private static Func<Target<TWriter, TName>, TSource, TWriter, Func<TWriter, CancellationToken, ValueTask>, CancellationToken, Task<long>>? Find()
        {
            if (Element is { } asynchronous)
            {
                return Bind(nameof(Sequence), asynchronous);
            }

            // The elements of a sequence in memory, one at a time, so that what is written can be sent on between them.
            // One that does not say what it holds has objects.
            return Routes.IsSequence(typeof(TSource)) && SourceKinds.Find(typeof(TSource)) is null
                ? Bind(nameof(InMemory), CollectionMaps.ElementType(typeof(TSource)) ?? typeof(object))
                : null;
        }

        private static Func<Target<TWriter, TName>, TSource, TWriter, Func<TWriter, CancellationToken, ValueTask>, CancellationToken, Task<long>> Bind(
            string method, Type element)
            => (Func<Target<TWriter, TName>, TSource, TWriter, Func<TWriter, CancellationToken, ValueTask>, CancellationToken, Task<long>>)
                typeof(AsyncWrites<TSource>).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(element)
                    .CreateDelegate(typeof(Func<Target<TWriter, TName>, TSource, TWriter, Func<TWriter, CancellationToken, ValueTask>, CancellationToken, Task<long>>));

        private static Task<long> Sequence<T>(Target<TWriter, TName> target, TSource items, TWriter writer,
            Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken)
            => target.WriteItemsAsync((IAsyncEnumerable<T>)(object)items!, writer, written, cancellationToken);

        private static Task<long> InMemory<T>(Target<TWriter, TName> target, TSource items, TWriter writer,
            Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken)
            => target.WriteItemsAsync(
                Streams.Async(items as IEnumerable<T> ?? ((IEnumerable)items!).Cast<T>(), cancellationToken), writer, written, cancellationToken);
    }
}
