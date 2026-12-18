using System.Text;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The property names a value is looked for under, in the order they are tried,
/// with the UTF-8 form of each made once when the value is described. Compared
/// by the names, so that two descriptions of one value are equal.
/// </summary>
internal sealed class JsonKeys : IEquatable<JsonKeys>
{
    /// <summary>What a name that is to be looked for exactly, as <c>[JsonPropertyName]</c> gives it, starts with when the source hands it to the engine and gets it back from it.</summary>
    private const char ExactMark = '\u0001';

    private readonly string[] _texts;

    /// <summary>
    /// For each name as it is given, then as <paramref name="naming"/> gives it, without repeats; a name
    /// made with <see cref="Exact"/> as it is, and nothing else.
    /// </summary>
    /// <param name="names">The names a member answers to, best first.</param>
    /// <param name="naming">How a name is changed to the form the JSON has; null for none.</param>
    public JsonKeys(IReadOnlyList<string> names, JsonNamingPolicy? naming)
    {
        List<string> texts = [];

        foreach (string name in names)
        {
            if (IsExact(name))
            {
                Add(texts, name[1..]);
                continue;
            }

            Add(texts, name);

            if (naming != null)
            {
                Add(texts, naming.ConvertName(name));
            }
        }

        Display = IsExact(names[0]) ? names[0][1..] : naming?.ConvertName(names[0]) ?? names[0];
        _texts = [.. texts];
        Utf8 = [.. _texts.Select(static text => Encoding.UTF8.GetBytes(text))];
    }

    /// <summary>The names in UTF-8, in the order they are tried.</summary>
    public byte[][] Utf8 { get; }

    /// <summary>The name that stands for the value in a message: the member's own name as the naming policy gives it.</summary>
    public string Display { get; }

    /// <summary>A name the naming policy does not change and the member's own name does not stand next to.</summary>
    /// <param name="name">The name as the attribute gives it.</param>
    public static string Exact(string name) => ExactMark + name;

    private static bool IsExact(string name) => name.Length > 0 && name[0] == ExactMark;

    public bool Equals(JsonKeys? other) => other != null && _texts.AsSpan().SequenceEqual(other._texts);

    public override bool Equals(object? obj) => Equals(obj as JsonKeys);

    public override int GetHashCode() => _texts[0].GetHashCode();

    private static void Add(List<string> texts, string text)
    {
        if (!texts.Contains(text))
        {
            texts.Add(text);
        }
    }
}
