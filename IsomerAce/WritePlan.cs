using System.Reflection;

namespace IsomerAce;

/// <summary>How one value of an item is written.</summary>
internal abstract record WriteHow;

/// <summary>A single value, converted to the type the put takes, and put.</summary>
/// <param name="Read">The value read as the put's type.</param>
/// <param name="Put">The put that takes it.</param>
internal sealed record PutHow(ReadPlan Read, PutFunction Put) : WriteHow;

/// <summary>An <see cref="object"/>, written as the class it turns out to have.</summary>
/// <param name="Read">The value read as an object.</param>
internal sealed record RuntimeHow(ReadPlan Read) : WriteHow;

/// <summary>An object, a collection or a dictionary, written by the target's method for its type.</summary>
/// <param name="Read">The value read as the type the method takes.</param>
/// <param name="Method">The method, held where compiled code can reach it.</param>
internal sealed record CallHow(ReadPlan Read, WriterMethod Method) : WriteHow;

/// <summary>An object with no scope of its own: its values are written in its place.</summary>
/// <param name="Values">The values inside the object, named with the object's name in front.</param>
internal sealed record FlatHow(WriteValue[] Values) : WriteHow
{
    /// <summary>The values that are written, also those of the objects inside the object.</summary>
    public IEnumerable<WriteValue> Leaves => Values.SelectMany(value => value.How switch
    {
        FlatHow flat => flat.Leaves,
        LeftOutHow => [],
        _ => [value],
    });
}

/// <summary>A value the target has no way to write.</summary>
/// <param name="Label">What <see cref="Target{TWriter, TName}.Unwritten{TSource}()"/> says of it.</param>
internal sealed record LeftOutHow(string Label) : WriteHow;

/// <summary>One value of a source, and how it is written.</summary>
/// <param name="Text">The name the source gives the value, with the names of the objects it is inside in front.</param>
/// <param name="Name">The name as the target takes it (the name function's result); null for a value written without a name, or under the name its method is given.</param>
/// <param name="Value">What to read.</param>
/// <param name="How">What is done with it.</param>
internal sealed record WriteValue(string Text, object? Name, SourceValue Value, WriteHow How);

/// <summary>
/// What is written for a source type in one context, as data: the values,
/// what is around them, and what is left out. The method, <c>Names</c> and
/// <c>Unwritten</c> are all made from it.
/// </summary>
/// <param name="Type">The type of the item.</param>
/// <param name="Named">Whether the item is written under a name: a member of an object, an entry of a dictionary.</param>
/// <param name="Source">The source the values are read from.</param>
internal abstract record WritePlan(Type Type, bool Named, MapSource Source)
{
    /// <summary>What begins what is written; null for nothing.</summary>
    public Delegate? Begin { get; init; }

    /// <summary>What ends what is written; null for nothing.</summary>
    public Delegate? End { get; init; }

    /// <summary>What is written for an item that is null; null for nothing.</summary>
    public Delegate? NullItem { get; init; }

    /// <summary>What is written for a value that is missing; null for nothing.</summary>
    public Delegate? NullValue { get; init; }

    /// <summary>The names of the values written at the top level, as the source has them.</summary>
    public virtual IReadOnlyList<string> Names => [];

    /// <summary>
    /// The names every row of the item has where the plan alone says them: those of an object, or of the
    /// objects of a sequence. Null where only an item does (a dictionary, an element declared as an object).
    /// </summary>
    public virtual IReadOnlyList<string>? RowNames => null;

    /// <summary>What is left out, as the type and member, or the name of a column.</summary>
    public virtual IReadOnlyList<string> Unwritten => [];
}

/// <summary>A single value: the item itself is what is put.</summary>
/// <param name="Type">The type of the item.</param>
/// <param name="Named">Whether it is written under a name, which the method is given.</param>
/// <param name="Source">The source, which here has no values of its own.</param>
/// <param name="Value">The item as a value.</param>
internal sealed record ValueWrite(Type Type, bool Named, MapSource Source, WriteValue Value) : WritePlan(Type, Named, Source)
{
    /// <summary>What the target has no way to write is the value itself.</summary>
    public override IReadOnlyList<string> Unwritten => Value.How is LeftOutHow left ? [left.Label] : [];
}

/// <summary>An object: the values its source has, one after the other.</summary>
/// <param name="Type">The type of the item.</param>
/// <param name="Named">Whether it is written under a name.</param>
/// <param name="Source">The source the values are read from.</param>
/// <param name="Values">The values, in the source's order.</param>
internal sealed record ObjectWrite(Type Type, bool Named, MapSource Source, WriteValue[] Values) : WritePlan(Type, Named, Source)
{
    /// <summary>What is written for a member, a flattened member or a column that is missing or null; null for nothing.</summary>
    public Delegate? NullMember { get; init; }

    private IReadOnlyList<string>? _names;

    public override IReadOnlyList<string> Names => _names ??= [.. Values.SelectMany(Written)];

    public override IReadOnlyList<string> RowNames => Names;

    public override IReadOnlyList<string> Unwritten => [.. Values.SelectMany(LeftOut)];

    private static IEnumerable<string> Written(WriteValue value)
        => value.How switch
        {
            FlatHow flat => flat.Leaves.Select(leaf => leaf.Text),
            LeftOutHow => [],
            _ => [value.Text],
        };

    private static IEnumerable<string> LeftOut(WriteValue value)
        => value.How switch
        {
            FlatHow flat => flat.Values.SelectMany(LeftOut),
            LeftOutHow left => [left.Label],
            _ => [],
        };
}

/// <summary>A sequence: its elements, each written by the method for their type.</summary>
/// <param name="Type">The type of the sequence.</param>
/// <param name="Named">Whether it is written under a name.</param>
/// <param name="Source">The source, which here has no values of its own.</param>
/// <param name="Element">The type of an element.</param>
/// <param name="ElementMethod">The method that writes one element.</param>
internal sealed record CollectionWrite(Type Type, bool Named, MapSource Source, Type Element, WriterMethod ElementMethod)
    : WritePlan(Type, Named, Source)
{
    public override IReadOnlyList<string>? RowNames => ElementMethod.Plan?.RowNames;

    public override IReadOnlyList<string> Unwritten => WriterMethod.LeftOut(ElementMethod);
}

/// <summary>A dictionary with string keys, or keys that have a text: its entries, each written under its key.</summary>
/// <param name="Type">The type of the dictionary.</param>
/// <param name="Named">Whether it is written under a name.</param>
/// <param name="Source">The source, which here has no values of its own.</param>
/// <param name="Key">The type of a key.</param>
/// <param name="Value">The type of a value.</param>
/// <param name="ValueMethod">The method that writes one value under a name.</param>
internal sealed record DictionaryWrite(Type Type, bool Named, MapSource Source, Type Key, Type Value, WriterMethod ValueMethod)
    : WritePlan(Type, Named, Source)
{
    /// <summary>Whether the text of a key is what a conversion of the caller's gives.</summary>
    public bool IsConverted { get; init; }

    public override IReadOnlyList<string> Unwritten => WriterMethod.LeftOut(ValueMethod);
}

/// <summary>
/// The compiled method for one type in one context, held by the code that
/// calls it: the holder is made before the method, so that a type that
/// contains itself can refer to its own method. The method takes the item,
/// the writer, the name where the item is written under one, and last how
/// many objects, collections and dictionaries the item is inside.
/// </summary>
internal abstract class WriterMethod
{
    /// <summary>What is written, once the method is made.</summary>
    public WritePlan? Plan { get; set; }

    /// <summary>The holder's field that has the method, for compiled code to read.</summary>
    public abstract FieldInfo MethodField { get; }

    /// <summary>The <c>Invoke</c> of the method's delegate type.</summary>
    public abstract MethodInfo Invoke { get; }

    /// <summary>
    /// The method with the form of it that starts a write, a <see cref="WriteStart{TItem, TWriter}"/> in a box:
    /// made the first time it is asked for, and the same one from then on.
    /// </summary>
    public object? Start;

    /// <summary>
    /// What the method for an element or a value leaves out. Only what that
    /// method itself leaves out: a method it calls is not looked into, so a
    /// type that contains itself ends the list.
    /// </summary>
    public static IReadOnlyList<string> LeftOut(WriterMethod method)
        => method.Plan is ValueWrite or ObjectWrite ? method.Plan.Unwritten : [];

    /// <summary>Gives the holder its method.</summary>
    public abstract void Set(Delegate method);

    /// <summary>A holder for the delegate type <paramref name="delegateType"/>.</summary>
    public static WriterMethod Create(Type delegateType)
        => (WriterMethod)Activator.CreateInstance(typeof(WriterMethod<>).MakeGenericType(delegateType))!;
}

/// <summary>A <see cref="WriterMethod"/> for one delegate type.</summary>
internal sealed class WriterMethod<TDelegate> : WriterMethod where TDelegate : Delegate
{
    private static readonly FieldInfo Field = typeof(WriterMethod<TDelegate>).GetField(nameof(Method))!;
    private static readonly MethodInfo InvokeMethod = typeof(TDelegate).GetMethod("Invoke")!;

    /// <summary>The method; null until it is made.</summary>
    public TDelegate? Method;

    public override FieldInfo MethodField => Field;

    public override MethodInfo Invoke => InvokeMethod;

    public override void Set(Delegate method) => Method = (TDelegate)method;
}

/// <summary>The method that writes the items of a source that is not registered, and what it writes.</summary>
internal sealed record SourceWrite<TItem, TWriter>(WriteStart<TItem, TWriter> Start, WritePlan Plan);

/// <summary>
/// A method that writes an item at a depth, and the form of it that a caller outside the compiled methods is
/// given, which starts a write: the item is the outermost, at depth 0.
/// </summary>
internal readonly struct WriteStart<TItem, TWriter>
{
    /// <summary>The method, and a form that starts a write made for it.</summary>
    /// <param name="method">Writes an item that is inside as many objects, collections and dictionaries as its last argument says.</param>
    public WriteStart(Action<TItem, TWriter, int> method)
        : this(method, new Outermost(method).Write)
    {
    }

    /// <summary>The two forms of a method that are held already, as those of an item type that both take.</summary>
    public WriteStart(Action<TItem, TWriter, int> method, Action<TItem, TWriter> top)
    {
        Method = method;
        Top = top;
    }

    /// <summary>The method, for what passes the depth on or starts a write of its own.</summary>
    public Action<TItem, TWriter, int> Method { get; }

    /// <summary>The method as one that writes an outermost item.</summary>
    public Action<TItem, TWriter> Top { get; }

    private sealed class Outermost(Action<TItem, TWriter, int> method)
    {
        public void Write(TItem item, TWriter writer) => method(item, writer, 0);
    }
}
