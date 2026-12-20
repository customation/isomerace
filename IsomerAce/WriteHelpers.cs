using System.Collections;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IsomerAce;

/// <summary>What the start of every compiled method for an object calls.</summary>
internal static class WriteGuard
{
    /// <summary>
    /// Fails with a message that says what is wrong when the stack is about to
    /// run out, which for a method that calls itself through the objects it
    /// writes is a graph that contains itself.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void EnsureStack()
    {
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
        }
        catch (InsufficientExecutionStackException error)
        {
            throw new InvalidOperationException(
                "The objects are nested too deep to write. A graph with a cycle cannot be written.", error);
        }
    }
}

/// <summary>
/// What compiled methods call for the parts that are the same for every type:
/// the elements of a collection, the entries of a dictionary.
/// </summary>
internal static class WriteHelpers<TWriter, TName>
{
    /// <summary>Every element of a sequence, through the method for the element's type.</summary>
    public static void Elements<TElement>(IEnumerable<TElement> elements, TWriter writer, Action<TElement, TWriter> element)
    {
        foreach (TElement item in elements)
        {
            element(item, writer);
        }
    }

    /// <summary>Every element of a sequence that does not say what it holds, each as the class it is.</summary>
    public static void ObjectElements(IEnumerable elements, TWriter writer, Action<object?, TWriter> element)
    {
        foreach (object? item in elements)
        {
            element(item, writer);
        }
    }

    /// <summary>As <see cref="Elements{TElement}"/>, for a list, without an enumerator.</summary>
    public static void ListElements<TElement>(List<TElement> elements, TWriter writer, Action<TElement, TWriter> element)
    {
        foreach (TElement item in CollectionsMarshal.AsSpan(elements))
        {
            element(item, writer);
        }
    }

    /// <summary>As <see cref="Elements{TElement}"/>, for an array, without an enumerator.</summary>
    public static void ArrayElements<TElement>(TElement[] elements, TWriter writer, Action<TElement, TWriter> element)
    {
        foreach (TElement item in elements)
        {
            element(item, writer);
        }
    }

    /// <summary>Every entry of a dictionary: its key is the name, its value is written by the method for the value's type.</summary>
    public static void Entries<TValue>(
        IEnumerable<KeyValuePair<string, TValue>> entries, TWriter writer, Action<TValue, TWriter, TName> value, WriteTable<TWriter, TName> table)
    {
        foreach (KeyValuePair<string, TValue> entry in entries)
        {
            value(entry.Value, writer, table.KeyName(entry.Key));
        }
    }

    /// <summary>As <see cref="Entries{TValue}"/>, for a <see cref="Dictionary{TKey, TValue}"/>, without an enumerator.</summary>
    public static void DictionaryEntries<TValue>(
        Dictionary<string, TValue> entries, TWriter writer, Action<TValue, TWriter, TName> value, WriteTable<TWriter, TName> table)
    {
        foreach (KeyValuePair<string, TValue> entry in entries)
        {
            value(entry.Value, writer, table.KeyName(entry.Key));
        }
    }
}

/// <summary>Writes a value whose class is only known when it is met, by the method for that class.</summary>
internal abstract class RuntimeWriter<TWriter, TName>
{
    /// <summary>Writes <paramref name="value"/>, which is not null, under a name.</summary>
    public abstract void Named(object value, TWriter writer, TName name);

    /// <summary>Writes <paramref name="value"/>, which is not null, without a name.</summary>
    public abstract void Element(object value, TWriter writer);

    /// <summary>Writes every item <paramref name="value"/> holds, as a collection without a name; how many there were.</summary>
    public abstract long All(object value, TWriter writer);

    /// <summary>The method for items of this class, bound to the shape <paramref name="sample"/> has.</summary>
    public abstract Action<object, TWriter> For(object sample);

    /// <summary>What is written for the shape <paramref name="sample"/> has.</summary>
    public abstract WritePlan Plan(object sample);
}

/// <summary>The writer for one class: each method is compiled the first time a value of the class is written in that context.</summary>
internal sealed class RuntimeWriter<TWriter, TName, TClass>(WriteTable<TWriter, TName> table) : RuntimeWriter<TWriter, TName>
{
    private WriterMethod<Action<TClass, TWriter, TName>>? _named;
    private WriterMethod<Action<TClass, TWriter>>? _element;
    private Func<TClass, TWriter, long>? _all;

    public override void Named(object value, TWriter writer, TName name)
    {
        _named ??= (WriterMethod<Action<TClass, TWriter, TName>>)table.Method(typeof(TClass), named: true);
        _named.Method!((TClass)value, writer, name);
    }

    public override void Element(object value, TWriter writer)
    {
        _element ??= (WriterMethod<Action<TClass, TWriter>>)table.Method(typeof(TClass), named: false);
        _element.Method!((TClass)value, writer);
    }

    public override long All(object value, TWriter writer)
    {
        _all ??= table.Many<TClass>();
        return _all((TClass)value, writer);
    }

    public override Action<object, TWriter> For(object sample)
    {
        Action<TClass, TWriter> write = table.ForSample((TClass)sample);
        return (value, writer) => write((TClass)value, writer);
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
