using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IsomerAce;

/// <summary>What the start of every compiled method for an object, a collection or a dictionary checks.</summary>
internal static class WriteGuard
{
    /// <summary>
    /// How many objects, collections and dictionaries may be inside one another in what is written by a
    /// target that is given no number of its own. A limit is the same on every runtime and operating
    /// system, whatever the size of the stack, and it is a constant of every method compiled for its target.
    /// </summary>
    public const int DefaultMaxDepth = 1000;

    /// <summary>
    /// The depths at which the stack is looked at, as a mask: the outermost level and every 16th after it,
    /// which is where the depth has none of these bits.
    /// </summary>
    public const int StackMask = 15;

    /// <summary>
    /// How many values an object may have for its method to look at the stack at every 16th level only.
    /// The frame of a method grows with the values it reads, by 20 to 56 bytes for each of the usual kinds where the
    /// runtime keeps them all on the stack, and the frames of 16 levels must be small beside what a
    /// runtime holds back when it calls the stack sufficient: about 128 KB on .NET 8 and .NET 10, half
    /// of the stack on .NET Framework. A method for more values looks at the stack on every level.
    /// </summary>
    public const int WideObject = 16;

    /// <summary>
    /// Fails with a message that says what is wrong when <paramref name="depth"/> is beyond the limit,
    /// which for a method that calls itself through the objects it writes is a graph that contains
    /// itself, or when the stack is about to run out. A compiled method calls this at the depths that
    /// <see cref="StackMask"/> picks and beyond the limit, and nothing at any other depth.
    /// </summary>
    /// <param name="depth">How many objects, collections and dictionaries the one that is written is inside.</param>
    /// <param name="maxDepth">The limit of the target the method is compiled for: how many may be inside one another.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Check(int depth, int maxDepth)
    {
        if (depth >= maxDepth)
        {
            throw TooDeep(null);
        }

        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
        }
        catch (InsufficientExecutionStackException error)
        {
            throw TooDeep(error);
        }
    }

    private static InvalidOperationException TooDeep(Exception? inner)
        => new("The objects are nested too deep to write. A graph with a cycle cannot be written.", inner);
}

/// <summary>
/// What compiled methods call for the parts that are the same for every type:
/// the elements of a collection, the entries of a dictionary. The depth each
/// takes is that of the elements or the values, which it hands to their method.
/// </summary>
internal static class WriteHelpers<TWriter, TName>
{
    /// <summary>Every element of a sequence, through the method for the element's type.</summary>
    public static void Elements<TElement>(IEnumerable<TElement> elements, TWriter writer, Action<TElement, TWriter, int> element, int depth)
    {
        foreach (TElement item in elements)
        {
            element(item, writer, depth);
        }
    }

    /// <summary>Every element of a sequence that does not say what it holds, each as the class it is.</summary>
    public static void ObjectElements(IEnumerable elements, TWriter writer, Action<object?, TWriter, int> element, int depth)
    {
        foreach (object? item in elements)
        {
            element(item, writer, depth);
        }
    }

    /// <summary>As <see cref="Elements{TElement}"/>, for a list, without an enumerator.</summary>
    public static void ListElements<TElement>(List<TElement> elements, TWriter writer, Action<TElement, TWriter, int> element, int depth)
    {
        foreach (TElement item in CollectionsMarshal.AsSpan(elements))
        {
            element(item, writer, depth);
        }
    }

    /// <summary>As <see cref="Elements{TElement}"/>, for an array, without an enumerator.</summary>
    public static void ArrayElements<TElement>(TElement[] elements, TWriter writer, Action<TElement, TWriter, int> element, int depth)
    {
        foreach (TElement item in elements)
        {
            element(item, writer, depth);
        }
    }

    /// <summary>Every entry of a dictionary: its key is the name, its value is written by the method for the value's type.</summary>
    public static void Entries<TValue>(
        IEnumerable<KeyValuePair<string, TValue>> entries, TWriter writer, Action<TValue, TWriter, TName, int> value, WriteTable<TWriter, TName> table, int depth)
    {
        foreach (KeyValuePair<string, TValue> entry in entries)
        {
            value(entry.Value, writer, table.KeyName(entry.Key), depth);
        }
    }

    /// <summary>As <see cref="Entries{TValue}"/>, for keys that have a text, which is the name.</summary>
    public static void TextKeyEntries<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> entries, TWriter writer, Action<TValue, TWriter, TName, int> value, WriteTable<TWriter, TName> table, int depth)
    {
        TextKeysAttribute? plain = KeyTexts.IsPlain(typeof(TKey)) ? table.Target.TextKeys : null;

        foreach (KeyValuePair<TKey, TValue> entry in entries)
        {
            string text = KeyTexts.Text(entry.Key);
            value(entry.Value, writer, plain != null ? (TName)plain.PlainName(text) : table.KeyName(text), depth);
        }
    }

    /// <summary>As <see cref="Entries{TValue}"/>, for keys whose name is what the caller's conversion to text gives.</summary>
    public static void ConvertedKeyEntries<TKey, TValue>(
        IEnumerable<KeyValuePair<TKey, TValue>> entries, TWriter writer, Action<TValue, TWriter, TName, int> value, WriteTable<TWriter, TName> table, int depth)
    {
        Func<TKey, string?> text = (Func<TKey, string?>)Conversions.Find(typeof(TKey), typeof(string))!.CreateDelegate(typeof(Func<TKey, string?>));

        foreach (KeyValuePair<TKey, TValue> entry in entries)
        {
            string name = text(entry.Key) ?? throw new InvalidOperationException($"The conversion of the key '{entry.Key}' ({typeof(TKey).Name}) to a String gave null.");
            value(entry.Value, writer, table.KeyName(name), depth);
        }
    }

    /// <summary>As <see cref="Entries{TValue}"/>, for a <see cref="Dictionary{TKey, TValue}"/>, without an enumerator.</summary>
    public static void DictionaryEntries<TValue>(
        Dictionary<string, TValue> entries, TWriter writer, Action<TValue, TWriter, TName, int> value, WriteTable<TWriter, TName> table, int depth)
    {
        foreach (KeyValuePair<string, TValue> entry in entries)
        {
            value(entry.Value, writer, table.KeyName(entry.Key), depth);
        }
    }
}

/// <summary>Writes a value whose class is only known when it is met, by the method for that class.</summary>
internal abstract class RuntimeWriter<TWriter, TName>
{
    /// <summary>Writes <paramref name="value"/>, which is not null, under a name, at <paramref name="depth"/>.</summary>
    public abstract void Named(object value, TWriter writer, TName name, int depth);

    /// <summary>Writes <paramref name="value"/>, which is not null, without a name, at <paramref name="depth"/>.</summary>
    public abstract void Element(object value, TWriter writer, int depth);

    /// <summary>Writes every item <paramref name="value"/> holds, as a collection without a name; how many there were.</summary>
    public abstract long All(object value, TWriter writer);

    /// <summary>As <see cref="All"/>, as an awaited write has it: <see cref="Target{TWriter, TName}.WriteManyAsync"/> for this class.</summary>
    public abstract Task<long> AllAsync(object value, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken);

    /// <summary>The names of the rows the items of <paramref name="value"/> are written as: <see cref="Target{TWriter, TName}.RowNamesOfMany"/> for this class.</summary>
    public abstract IReadOnlyList<string>? RowNamesOfMany(object value);

    /// <summary>The method for items of this class, bound to the shape <paramref name="sample"/> has.</summary>
    public abstract Action<object, TWriter, int> For(object sample);

    /// <summary>What is written for the shape <paramref name="sample"/> has.</summary>
    public abstract WritePlan Plan(object sample);
}

/// <summary>The writer for one class: each method is compiled the first time a value of the class is written in that context.</summary>
internal sealed class RuntimeWriter<TWriter, TName, TClass>(WriteTable<TWriter, TName> table) : RuntimeWriter<TWriter, TName>
{
    private WriterMethod<Action<TClass, TWriter, TName, int>>? _named;
    private WriterMethod<Action<TClass, TWriter, int>>? _element;
    private Func<TClass, TWriter, long>? _all;

    public override void Named(object value, TWriter writer, TName name, int depth)
    {
        _named ??= (WriterMethod<Action<TClass, TWriter, TName, int>>)table.Method(typeof(TClass), named: true);
        _named.Method!((TClass)value, writer, name, depth);
    }

    public override void Element(object value, TWriter writer, int depth)
    {
        _element ??= (WriterMethod<Action<TClass, TWriter, int>>)table.Method(typeof(TClass), named: false);
        _element.Method!((TClass)value, writer, depth);
    }

    public override long All(object value, TWriter writer)
    {
        _all ??= table.Many<TClass>();
        return _all((TClass)value, writer);
    }

    public override Task<long> AllAsync(object value, TWriter writer, Func<TWriter, CancellationToken, ValueTask> written, CancellationToken cancellationToken)
        => table.Target.WriteManyAsync((TClass)value, writer, written, cancellationToken);

    public override IReadOnlyList<string>? RowNamesOfMany(object value) => table.Target.RowNamesOfMany((TClass)value);

    public override Action<object, TWriter, int> For(object sample)
    {
        Action<TClass, TWriter, int> write = table.ForSample((TClass)sample).Method;
        return (value, writer, depth) => write((TClass)value, writer, depth);
    }

    public override WritePlan Plan(object sample) => table.PlanOf((TClass)sample);
}

/// <summary>A sequence that counts the elements that pass, for a write that says how many it wrote.</summary>
internal sealed class CountingSequence<T>(IEnumerable<T> items) : IEnumerable<T>
{
    /// <summary>How many elements have been taken.</summary>
    public long Count { get; private set; }

    public IEnumerator<T> GetEnumerator()
    {
        foreach (T item in items)
        {
            Count++;
            yield return item;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
