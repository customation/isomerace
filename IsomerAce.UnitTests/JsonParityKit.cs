using System.Reflection;
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// What a read of JSON gave or threw: the value written out, or the exception's class, its full message, and the
/// class of the exception inside it.
/// </summary>
internal sealed record JsonOutcome(string? Value, string? Error, string? Message, string? Inner)
{
    /// <summary>The outcome of <paramref name="read"/>.</summary>
    public static JsonOutcome Of<T>(Func<T> read)
    {
        try
        {
            return new(Written(read()), null, null, null);
        }
        catch (Exception error)
        {
            return new(null, error.GetType().FullName!, error.Message, error.InnerException?.GetType().FullName);
        }
    }

    /// <summary>The value written out member by member, with the elements of a document as the JSON they hold.</summary>
    private static string Written(object? value)
    {
        StringBuilder text = new();
        Dump(text, value, 0);
        return text.ToString();
    }

    private static void Dump(StringBuilder text, object? value, int depth)
    {
        switch (value)
        {
            case null:
                text.Append("null");
                return;
            case JsonElement element:
                text.Append(element.ValueKind == JsonValueKind.Undefined ? "undefined" : element.GetRawText());
                return;
            case string or char or bool or Enum or Guid or Uri or Version:
                text.Append('"').Append(value).Append('"');
                return;
            case byte[] bytes:
                text.Append("bytes ").Append(Convert.ToBase64String(bytes));
                return;
            case System.Collections.IDictionary dictionary:
                text.Append('{');

                foreach (System.Collections.DictionaryEntry entry in dictionary)
                {
                    text.Append(entry.Key).Append(':');
                    Dump(text, entry.Value, depth + 1);
                    text.Append(',');
                }

                text.Append('}');
                return;
            case System.Collections.IEnumerable items:
                text.Append('[');

                foreach (object? item in items)
                {
                    Dump(text, item, depth + 1);
                    text.Append(',');
                }

                text.Append(']');
                return;
        }

        Type type = value.GetType();
        PropertyInfo[] properties = type.GetProperties().Where(property => property.GetIndexParameters().Length == 0).OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
        FieldInfo[] fields = type.GetFields().Where(field => !field.IsStatic).OrderBy(field => field.Name, StringComparer.Ordinal).ToArray();

        if (type.IsPrimitive || depth > 30 || (properties.Length == 0 && fields.Length == 0) || type.Namespace == "System" || type.Namespace == "System.Numerics")
        {
            text.Append(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
            return;
        }

        text.Append(type.Name).Append('{');

        foreach (PropertyInfo property in properties)
        {
            text.Append(property.Name).Append('=');
            Dump(text, property.GetValue(value), depth + 1);
            text.Append(';');
        }

        foreach (FieldInfo field in fields)
        {
            text.Append(field.Name).Append('=');
            Dump(text, field.GetValue(value), depth + 1);
            text.Append(';');
        }

        text.Append('}');
    }
}

/// <summary>
/// Reads one text through the two paths of <see cref="JsonSource"/>: from the reader as <c>Read</c> does, and the way
/// a parsed document is read.
/// </summary>
internal static class JsonParity
{
    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>Whether <c>Read</c> builds the type from the reader.</summary>
    public static bool ReadsFromTheReader(Type type)
        => typeof(JsonSource).GetMethod("Reads", Private)!.MakeGenericMethod(type).Invoke(JsonSource.Default, []) != null;

    /// <summary>What reading the bytes as one <typeparamref name="T"/> gives, from the reader.</summary>
    public static JsonOutcome Reader<T>(byte[] utf8) => JsonOutcome.Of(() => JsonSource.Default.Read<T>(utf8));

    /// <summary>What reading the bytes as one <typeparamref name="T"/> gives, from the parsed document.</summary>
    public static JsonOutcome Parsed<T>(byte[] utf8) => JsonOutcome.Of(() => ParsedRead<T>(utf8, "Root"));

    /// <summary>What reading the bytes as the elements of an array gives, from the reader.</summary>
    public static JsonOutcome ReaderAll<T>(byte[] utf8) => JsonOutcome.Of(() => JsonSource.Default.ReadAll<T>(utf8));

    /// <summary>What reading the bytes as the elements of an array gives, from the parsed document.</summary>
    public static JsonOutcome ParsedAll<T>(byte[] utf8) => JsonOutcome.Of(() => ParsedRead<T>(utf8, "Elements"));

    /// <summary>What reading the elements of an array from a stream that gives <paramref name="block"/> bytes at a time gives.</summary>
    public static JsonOutcome Streamed<T>(byte[] utf8, int block)
        => JsonOutcome.Of(() => Mapper<T>.Stream(Json.From(new Blocks(utf8, block))).ToList());

    /// <summary>The same, without blocking.</summary>
    public static JsonOutcome StreamedAsync<T>(byte[] utf8, int block)
        => JsonOutcome.Of(() => Collect(Mapper<T>.StreamAsync(Json.From(new Blocks(utf8, block)))).GetAwaiter().GetResult());

    private static async Task<List<T>> Collect<T>(IAsyncEnumerable<T> items)
    {
        List<T> all = [];

        await foreach (T item in items)
        {
            all.Add(item);
        }

        return all;
    }

    private static object? ParsedRead<T>(byte[] utf8, string method)
    {
        JsonSource source = JsonSource.Default;
        MethodInfo read = typeof(JsonSource).GetMethods(Private)
            .Single(candidate => candidate.Name == method && candidate.GetParameters()[0].ParameterType == typeof(JsonElement))
            .MakeGenericMethod(typeof(T));

        using JsonDocument document = JsonDocument.Parse(utf8);

        try
        {
            return read.Invoke(source, [document.RootElement]);
        }
        catch (TargetInvocationException error)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException!).Throw();
            throw;
        }
    }
}

/// <summary>A stream that gives at most a chosen number of bytes for each read.</summary>
internal sealed class Blocks(byte[] data, int size) : Stream
{
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => data.Length;

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int given = Math.Min(Math.Min(size, count), data.Length - _position);
        Array.Copy(data, _position, buffer, offset, given);
        _position += given;
        return given;
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return Read(buffer, offset, count);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>
/// Makes JSON for a type with a fixed seed: every member left out, in any order, null, of a kind that is wrong, with names that
/// are escaped, in both casings, repeated, and with members the type does not have.
/// </summary>
internal sealed class JsonGenerator(int seed)
{
    private static readonly string[] Junk =
    [
        "null", "true", "false", "0", "-1", "1.5", "1e3", "3000000000", "\"x\"", "\"\"", "[]", "[1,\"a\",null]", "{}",
        "{\"a\":1}", "\"2020-01-01\"", "\"5\"", "-0", "1E400", "123456789012345678901234567890", "\"Red\"", "\"ab\"", "\" 01:02:03\"", "\"7\"",
        "\"nope\"", "-1.5e400", "1.0", "70000", "-70000", "99999999999",
    ];

    private static readonly string[] Strings =
    [
        "\"abc\"", "\"\"", "\"a\\\"b\"", "\"caf\\u00e9\"", "\"line\\nbreak\"", "\"\u65e5\u672c\u8a9e\"", "\"x\"", "\"with space\"",
    ];

    private static readonly Dictionary<Type, string[]> Numbers = new()
    {
        [typeof(byte)] = ["0", "1", "5", "100", "200", "255"],
        [typeof(sbyte)] = ["0", "1", "-1", "100", "-100", "127", "-128"],
        [typeof(short)] = ["0", "1", "-1", "1000", "-30000", "32000"],
        [typeof(ushort)] = ["0", "1", "1000", "65000"],
        [typeof(int)] = ["0", "1", "-1", "70000", "2147483647", "-2147483648"],
        [typeof(uint)] = ["0", "1", "70000", "4000000000"],
        [typeof(long)] = ["0", "1", "-1", "70000", "9223372036854775807", "-9223372036854775808"],
        [typeof(ulong)] = ["0", "1", "70000", "18446744073709551615"],
        [typeof(IntPtr)] = ["0", "5", "-70000"],
        [typeof(UIntPtr)] = ["0", "5", "70000"],
    };

    private readonly Random _random = new(seed);

    /// <summary>How many more values that cannot be read this document may hold.</summary>
    private int _defects;

    /// <summary>One JSON value that is valid for <paramref name="type"/>, deep to <paramref name="depth"/> levels of objects.</summary>
    public string Value(Type type, int depth = 3)
    {
        Type core = Nullable.GetUnderlyingType(type) ?? type;

        if (Scalar(core) is { } scalar)
        {
            return scalar;
        }

        if (core.IsArray)
        {
            return ListOf(core.GetElementType()!, depth);
        }

        if (core.IsGenericType)
        {
            Type definition = core.GetGenericTypeDefinition();

            if (definition == typeof(Dictionary<,>) || definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
            {
                return DictionaryOf(core.GetGenericArguments()[1], depth);
            }

            return ListOf(core.GetGenericArguments()[0], depth);
        }

        return depth <= 0 ? "null" : Members(core, depth - 1);
    }

    /// <summary>One JSON object for <paramref name="type"/>, with at most <paramref name="defects"/> values that cannot be read as what they are for.</summary>
    public string Object(Type type, int depth = 3, int defects = 1)
    {
        _defects = defects;
        return Members(type, depth);
    }

    private string Members(Type type, int depth)
    {
        List<string> members = [];

        foreach (MemberInfo member in Members(type))
        {
            Type memberType = member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;
            int draw = _random.Next(100);

            if (draw < 12)
            {
                continue;
            }

            string value = draw < 80
                ? Value(memberType, depth)
                : draw < 90 ? Defect(memberType, depth) : "null";
            bool first = true;

            foreach (string name in Spellings(member.Name))
            {
                // The spelling that comes second, in a name that has two, has a value of its own: one that can be read or one that cannot.
                string given = first || _random.Next(100) < 50 ? value : _random.Next(100) < 50 ? Defect(memberType, depth) : Value(memberType, depth);
                first = false;
                members.Add(name + ":" + given);

                // A member that comes twice, the second time with another value that can be read or not; no null among the two, which
                // is the one difference between the two ways: the document has the last of them, and the reader keeps what it read first.
                if (given != "null" && _random.Next(100) < 8)
                {
                    string again = _random.Next(100) < 50 ? Defect(memberType, depth) : Value(memberType, depth);

                    if (again != "null")
                    {
                        members.Add(name + ":" + again);
                    }
                }
            }
        }

        for (int i = _random.Next(3); i > 0; i--)
        {
            members.Add("\"extra" + i + "\":" + Junk[_random.Next(Junk.Length)]);

            if (_random.Next(4) == 0)
            {
                members.Add("\"nested\":{\"a\":[1,{\"b\":null}],\"c\":\"d\"}");
            }
        }

        Shuffle(members);
        return "{" + string.Join(_random.Next(2) == 0 ? "," : " , ", members) + "}";
    }

    /// <summary>A JSON array of <paramref name="count"/> objects of <paramref name="type"/>.</summary>
    public string Array(Type type, int count, int defects = 1) => "[" + string.Join(",", Enumerable.Range(0, count).Select(_ => Object(type, 3, defects))) + "]";

    /// <summary>A value that may not be one the type reads: while this document has defects to spend.</summary>
    private string Defect(Type type, int depth)
    {
        if (_defects <= 0)
        {
            return Value(type, depth);
        }

        _defects--;
        return Junk[_random.Next(Junk.Length)];
    }

    private static IEnumerable<MemberInfo> Members(Type type)
        => type.GetProperties().Where(property => property.GetIndexParameters().Length == 0).Cast<MemberInfo>().Concat(type.GetFields().Where(field => !field.IsStatic));

    private IEnumerable<string> Spellings(string name)
    {
        string camel = char.ToLowerInvariant(name[0]) + name[1..];

        switch (_random.Next(10))
        {
            case 0:
                return [Quote(name)];
            case 1:
                return [Quote(name), Quote(camel)];
            case 2:
                return [Quote(camel), Quote(name)];
            case 3:
                return [Escaped(camel)];
            case 4:
                return [Escaped(name)];
            case 5:
                return [Quote(name.ToUpperInvariant())];
            default:
                return [Quote(camel)];
        }
    }

    private static string Quote(string name) => "\"" + name + "\"";

    /// <summary>The name with its first character written as a unicode escape.</summary>
    private static string Escaped(string name) => "\"\\u" + ((int)name[0]).ToString("x4") + name[1..] + "\"";

    private string ListOf(Type element, int depth)
    {
        int count = _random.Next(4);
        List<string> items = [];

        for (int i = 0; i < count; i++)
        {
            int draw = _random.Next(100);
            items.Add(draw < 10 ? Nothing(element, depth) : draw < 18 ? Defect(element, depth) : Value(element, depth));
        }

        return "[" + string.Join(",", items) + "]";
    }

    private string DictionaryOf(Type value, int depth)
    {
        int count = _random.Next(4);
        List<string> items = [];

        for (int i = 0; i < count; i++)
        {
            int draw = _random.Next(100);
            string key = _random.Next(5) == 0 ? "\"k\\u0031\"" : "\"k" + _random.Next(3) + "\"";
            items.Add(key + ":" + (draw < 10 ? Nothing(value, depth) : draw < 18 ? Defect(value, depth) : Value(value, depth)));
        }

        return "{" + string.Join(",", items) + "}";
    }

    /// <summary>A null where the type has one; where it has none, a null is a value that cannot be read.</summary>
    private string Nothing(Type type, int depth)
        => !type.IsValueType || Nullable.GetUnderlyingType(type) != null || type == typeof(JsonElement) ? "null" : Defect(type, depth);

    private string? Scalar(Type type)
    {
        if (type == typeof(bool))
        {
            return _random.Next(2) == 0 ? "true" : "false";
        }

        if (Numbers.TryGetValue(type, out string[]? numbers))
        {
            return numbers[_random.Next(numbers.Length)];
        }

        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal))
        {
            string[] fractions = ["1.5", "-0.25", "1e3", "0", "3.14159", "12.50", "-7"];
            return fractions[_random.Next(fractions.Length)];
        }

        if (type == typeof(string))
        {
            return Strings[_random.Next(Strings.Length)];
        }

        if (type == typeof(char))
        {
            return "\"" + (char)('a' + _random.Next(26)) + "\"";
        }

        if (type == typeof(Guid))
        {
            return "\"d3b07384-d9a1-4c7e-8b39-0c8f1a2e5b11\"";
        }

        if (type == typeof(DateTime))
        {
            return "\"2024-03-05T10:20:30Z\"";
        }

        if (type == typeof(DateTimeOffset))
        {
            return "\"2024-03-05T10:20:30+01:00\"";
        }

        if (type == typeof(TimeSpan))
        {
            return _random.Next(2) == 0 ? "\"01:02:03\"" : "\"-1.02:03:04.5\"";
        }

        if (type.Name is "DateOnly")
        {
            return "\"2024-03-05\"";
        }

        if (type.Name is "TimeOnly")
        {
            return _random.Next(2) == 0 ? "\"10:20\"" : "\"10:20:30.5\"";
        }

        if (type == typeof(Uri))
        {
            return "\"https://example.test/path?q=1\"";
        }

        if (type == typeof(Version))
        {
            return "\"1.2.3\"";
        }

        if (type == typeof(byte[]))
        {
            return "\"AQID\"";
        }

        if (type.IsEnum)
        {
            string[] names = Enum.GetNames(type);
            string name = names[_random.Next(names.Length)];

            return _random.Next(3) switch
            {
                0 => "\"" + name + "\"",
                1 => "\"" + name.ToLowerInvariant() + "\"",
                _ => new[] { "0", "1", "3", "5", "6", "99" }[_random.Next(6)],
            };
        }

        if (type.Name is "BigInteger" or "Int128")
        {
            return _random.Next(2) == 0 ? "123456789012345678" : "-42";
        }

        if (type.Name == "UInt128")
        {
            return _random.Next(2) == 0 ? "123456789012345678" : "42";
        }

        if (type.Name == "Half")
        {
            return "1.5";
        }

        if (type == typeof(JsonElement) || type == typeof(object))
        {
            string[] values = ["{\"a\":[1,2,{\"b\":null}]}", "[1,\"x\",true]", "\"text\"", "12.5", "false"];
            return values[_random.Next(values.Length)];
        }

        return null;
    }

    private void Shuffle(List<string> items)
    {
        // Keeps the order of a pair about half of the time, which is the order of the members of a type; the rest is any order.
        if (_random.Next(2) == 0)
        {
            return;
        }

        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}

/// <summary>The text of a document as bytes.</summary>
internal static class JsonBytes
{
    public static byte[] Of(string text) => Encoding.UTF8.GetBytes(text);
}
