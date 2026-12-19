using System.Text;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The property names an object type is read for, in UTF-8, and how to find which one a property
/// of the text is. Made once for each type when its method is compiled, and handed to every
/// object of that type that is read.
/// </summary>
/// <remarks>
/// <para>
/// The name the previous property led to is learned as the properties are read: JSON that comes in one
/// order again and again finds each name with one comparison. What is learned is written without a
/// lock to an array of ints; a read that sees an old value, or a half-written one, compares a name that does not
/// match, and finds the name the other way, so a wrong guess only costs that comparison.
/// </para>
/// <para>
/// A name that is not the guess is found by its bytes: a table with a chain for each place. A name
/// that is escaped in the text is not compared by its bytes, which are not the name, but by the reader.
/// </para>
/// </remarks>
internal sealed class JsonNames
{
    private readonly byte[][] _utf8;
    private readonly int[] _first;
    private readonly int[] _chain;
    private readonly int _mask;

    /// <summary>The place each name led to the last time: where the guess for what follows place <c>previous</c> is, at <c>previous + 1</c>. -1 for none.</summary>
    private readonly int[] _after;

    /// <summary>The names of <paramref name="names"/>, as they are to be found in the text.</summary>
    /// <param name="names">The texts, each once.</param>
    public JsonNames(IReadOnlyList<string> names)
    {
        _utf8 = new byte[names.Count][];

        int size = 4;

        while (size < names.Count * 2)
        {
            size <<= 1;
        }

        _first = new int[size];
        _chain = new int[names.Count];
        _mask = size - 1;
        _after = new int[names.Count + 1];
        Array.Fill(_first, -1);
        Array.Fill(_after, -1);

        for (int i = 0; i < names.Count; i++)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(names[i]);

            if (Array.FindIndex(_utf8, 0, i, other => other.AsSpan().SequenceEqual(bytes)) >= 0)
            {
                throw new InvalidOperationException($"Two members of one type are read from the JSON name '{names[i]}'.");
            }

            _utf8[i] = bytes;
            int slot = Hash(bytes) & _mask;
            _chain[i] = _first[slot];
            _first[slot] = i;
        }
    }

    /// <summary>
    /// The place of the name of the property the reader is on, in the list the names were made from; -1 for a
    /// name that is not among them.
    /// </summary>
    /// <param name="reader">The reader, on a property name.</param>
    /// <param name="previous">The place the property before this one led to, -1 for the first.</param>
    public int Find(ref Utf8JsonReader reader, int previous)
    {
        int[] after = _after;
        int guess = after[previous + 1];

        if (guess >= 0 && reader.ValueTextEquals(_utf8[guess]))
        {
            return guess;
        }

        int found = Search(ref reader);

        if (found >= 0)
        {
            after[previous + 1] = found;
        }

        return found;
    }

    private int Search(ref Utf8JsonReader reader)
    {
        if (reader.ValueIsEscaped || reader.HasValueSequence)
        {
            for (int i = 0; i < _utf8.Length; i++)
            {
                if (reader.ValueTextEquals(_utf8[i]))
                {
                    return i;
                }
            }

            return -1;
        }

        ReadOnlySpan<byte> text = reader.ValueSpan;

        for (int i = _first[Hash(text) & _mask]; i >= 0; i = _chain[i])
        {
            if (text.SequenceEqual(_utf8[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>A number from the length and three bytes of the name, which tells names of one type apart well enough that a place seldom holds two.</summary>
    private static int Hash(ReadOnlySpan<byte> text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        int hash = text.Length * 31 + text[0];
        hash = hash * 31 + text[text.Length - 1];
        return hash * 31 + text[text.Length >> 1];
    }
}
