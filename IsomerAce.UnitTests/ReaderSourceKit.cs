namespace IsomerAce.UnitTests;

/// <summary>What a token of a <see cref="Tokens"/> reader is.</summary>
internal enum TokenKind
{
    None,
    OpenObject,
    CloseObject,
    OpenList,
    CloseList,
    Text,
    Number,
    Null,
    End,
}

/// <summary>
/// A reader over text that a user might write for a format of their own: <c>{"id": 1, "tags": ["a", "b"]}</c>,
/// with the separators between tokens optional and no escapes in text. A ref struct, which cannot be the type argument of a <c>Func</c>.
/// </summary>
internal ref struct Tokens
{
    private readonly ReadOnlySpan<char> _text;
    private int _position;
    private int _start;
    private int _end;

    public Tokens(ReadOnlySpan<char> text)
    {
        _text = text;
    }

    public TokenKind Kind { get; private set; }

    /// <summary>The text of a text token, or the digits of a number.</summary>
    public readonly string Value => Kind switch
    {
        TokenKind.Text => _text[(_start + 1)..(_end - 1)].ToString(),
        _ => _text[_start.._end].ToString(),
    };

    /// <summary>Moves to the next token; false at the end.</summary>
    public bool Read()
    {
        while (_position < _text.Length && (char.IsWhiteSpace(_text[_position]) || _text[_position] is ',' or ':'))
        {
            _position++;
        }

        if (_position >= _text.Length)
        {
            Kind = TokenKind.End;
            return false;
        }

        _start = _position;
        char first = _text[_position];

        if (first is '{' or '}' or '[' or ']')
        {
            _position++;
            Kind = first switch { '{' => TokenKind.OpenObject, '}' => TokenKind.CloseObject, '[' => TokenKind.OpenList, _ => TokenKind.CloseList };
        }
        else if (first == '"')
        {
            _position++;

            while (_position < _text.Length && _text[_position] != '"')
            {
                _position++;
            }

            if (_position >= _text.Length)
            {
                throw new FormatException("A text is not closed.");
            }

            _position++;
            Kind = TokenKind.Text;
        }
        else if (char.IsDigit(first) || first == '-')
        {
            while (_position < _text.Length && (char.IsDigit(_text[_position]) || _text[_position] is '-' or '.'))
            {
                _position++;
            }

            Kind = TokenKind.Number;
        }
        else if (_text[_position..].StartsWith("null".AsSpan()))
        {
            _position += 4;
            Kind = TokenKind.Null;
        }
        else
        {
            throw new FormatException($"Unexpected '{first}'.");
        }

        _end = _position;
        return true;
    }

    /// <summary>Passes over the value the reader is on: to its last token.</summary>
    public void Skip()
    {
        if (Kind is not (TokenKind.OpenObject or TokenKind.OpenList))
        {
            return;
        }

        int depth = 0;

        do
        {
            depth += Kind is TokenKind.OpenObject or TokenKind.OpenList ? 1 : Kind is TokenKind.CloseObject or TokenKind.CloseList ? -1 : 0;

            if (depth > 0 && !Read())
            {
                throw new FormatException("The text ends inside a value.");
            }
        }
        while (depth > 0);
    }
}

/// <summary>A reader that is a class: the same calls, with the reader a reference.</summary>
internal sealed class TokenCursor(string[] tokens)
{
    public string Current => tokens[_at];

    public void Skip() => FlatReads.Skip(tokens, ref _at);

    public int NextMember(TokenNames names) => FlatReads.NextMember(tokens, ref _at, names);

    public bool NextItem() => FlatReads.NextItem(tokens, ref _at);

    public string? NextEntry() => FlatReads.NextEntry(tokens, ref _at);

    private int _at;
}

internal delegate T TokenRead<T>(ref Tokens reader);

internal delegate bool TokenIsNull(ref Tokens reader);

internal delegate void TokenSkip(ref Tokens reader);

internal delegate string? TokenBegin(ref Tokens reader);

internal delegate int TokenNextMember(ref Tokens reader, TokenNames names, int previous);

internal delegate bool TokenNextItem(ref Tokens reader);

internal delegate string? TokenNextEntry(ref Tokens reader);

/// <summary>What the source's lookup gives: the names that are wanted, with their places.</summary>
internal sealed class TokenNames(IReadOnlyList<string> names)
{
    private readonly Dictionary<string, int> _places = names.Select((name, place) => (name, place)).ToDictionary(pair => pair.name, pair => pair.place);

    public IReadOnlyList<string> Names => names;

    public int Find(string name) => _places.TryGetValue(name, out int place) ? place : -1;
}

/// <summary>The calls of a <see cref="TokenSource"/>, as a user would write them.</summary>
internal static class TokenReads
{
    public static string Describe(TokenKind kind) => kind switch
    {
        TokenKind.Text => "a text",
        TokenKind.Number => "a number",
        TokenKind.OpenObject => "an object",
        TokenKind.OpenList => "a list",
        TokenKind.Null => "a null",
        _ => "something else",
    };

    private static FormatException Wrong(string wanted, TokenKind kind) => new($"{wanted} is wanted, and this is {Describe(kind)}.");

    public static int Int(ref Tokens reader)
        => reader.Kind == TokenKind.Number ? int.Parse(reader.Value, System.Globalization.CultureInfo.InvariantCulture) : throw Wrong("A number", reader.Kind);

    public static long Long(ref Tokens reader)
        => reader.Kind == TokenKind.Number ? long.Parse(reader.Value, System.Globalization.CultureInfo.InvariantCulture) : throw Wrong("A number", reader.Kind);

    public static double Double(ref Tokens reader)
        => reader.Kind == TokenKind.Number ? double.Parse(reader.Value, System.Globalization.CultureInfo.InvariantCulture) : throw Wrong("A number", reader.Kind);

    public static string Text(ref Tokens reader)
        => reader.Kind == TokenKind.Text ? reader.Value : throw Wrong("A text", reader.Kind);

    public static bool IsNull(ref Tokens reader) => reader.Kind == TokenKind.Null;

    public static void Skip(ref Tokens reader) => reader.Skip();

    public static string? BeginObject(ref Tokens reader)
        => reader.Kind == TokenKind.OpenObject ? null : $"An object is wanted, and this is {Describe(reader.Kind)}.";

    public static string? BeginList(ref Tokens reader)
        => reader.Kind == TokenKind.OpenList ? null : $"A list is wanted, and this is {Describe(reader.Kind)}.";

    public static int NextMember(ref Tokens reader, TokenNames names, int previous)
    {
        while (reader.Read())
        {
            if (reader.Kind == TokenKind.CloseObject)
            {
                return -1;
            }

            string key = reader.Value;
            reader.Read();

            if (names.Find(key) is int place and >= 0)
            {
                return place;
            }

            reader.Skip();
        }

        throw new FormatException("The text ends inside an object.");
    }

    public static bool NextItem(ref Tokens reader)
    {
        reader.Read();

        return reader.Kind == TokenKind.End
            ? throw new FormatException("The text ends inside a list.")
            : reader.Kind != TokenKind.CloseList;
    }

    public static string? NextEntry(ref Tokens reader)
    {
        reader.Read();

        if (reader.Kind == TokenKind.CloseObject)
        {
            return null;
        }

        string key = reader.Value;
        reader.Read();
        return key;
    }
}

/// <summary>
/// A source of <see cref="Tokens"/>, written against the public API alone: the reads, the null test, how the
/// members, items and entries are met, and a lookup that is a dictionary of names.
/// </summary>
internal class TokenSource : ReaderSource
{
    public TokenSource()
        : base(typeof(TokenRead<>))
    {
        Value(new TokenRead<int>(TokenReads.Int));
        Value(new TokenRead<long>(TokenReads.Long));
        Value(new TokenRead<double>(TokenReads.Double));
        Value(new TokenRead<string>(TokenReads.Text));
        Value(OpenEnum);
        Null(new TokenIsNull(TokenReads.IsNull));
        Skip(new TokenSkip(TokenReads.Skip));
        Members(new TokenBegin(TokenReads.BeginObject), new TokenNextMember(TokenReads.NextMember));
        Items(new TokenBegin(TokenReads.BeginList), new TokenNextItem(TokenReads.NextItem));
        Entries(new TokenBegin(TokenReads.BeginObject), new TokenNextEntry(TokenReads.NextEntry));
    }

    /// <summary>The names of every lookup made, for the tests that look at what the engine asked for.</summary>
    public List<string[]> Lookups { get; } = [];

    public override string Description => "the tokens";

    protected override object Lookup(IReadOnlyList<string> names)
    {
        lock (Lookups)
        {
            Lookups.Add([.. names]);
        }

        return new TokenNames(names);
    }

    private static Delegate? OpenEnum(Type type)
        => type.IsEnum
            ? (Delegate)typeof(TokenSource).GetMethod(nameof(ReadEnum), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(type).Invoke(null, null)!
            : null;

    private static TokenRead<T> ReadEnum<T>() where T : struct, Enum
        => static (ref Tokens reader) => reader.Kind == TokenKind.Text
            ? (T)Enum.Parse(typeof(T), reader.Value)
            : throw new FormatException($"A text is wanted, and this is {TokenReads.Describe(reader.Kind)}.");
}

/// <summary>Reads a text into a target, as a user of the source would.</summary>
internal static class Reading
{
    public static T Read<T>(TokenSource source, string text)
    {
        Tokens reader = new(text);
        reader.Read();
        return source.For<TokenRead<T>>()(ref reader);
    }

    public static T Read<T>(string text) => Read<T>(Shared, text);

    public static readonly TokenSource Shared = new();
}
