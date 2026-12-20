using System.Globalization;
using System.Text;
using System.Text.Json;

namespace IsomerAce.UnitTests;

/// <summary>What a JSON target of the tests leaves out of what it could write.</summary>
[Flags]
public enum JsonLeaves
{
    None = 0,
    Nested = 1,
    Collection = 2,
    Items = 4,
    Item = 8,
    NullElement = 16,
    Null = 32,
}

/// <summary>
/// A target as a user would write it: JSON through a <see cref="Utf8JsonWriter"/>,
/// names encoded once, numbers registered before text so that an enum is a number.
/// </summary>
public sealed class JsonTarget : Target<Utf8JsonWriter, JsonEncodedText>
{
    public JsonTarget(bool camel = false, JsonLeaves leaves = JsonLeaves.None, bool textFirst = false)
        : base(name => JsonEncodedText.Encode(camel ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name))
    {
        if (textFirst)
        {
            Put<string>((writer, name, value) => writer.WriteString(name, value));
            PutElement<string>((writer, value) => writer.WriteStringValue(value));
        }

        Put<int>((writer, name, value) => writer.WriteNumber(name, value));
        Put<long>((writer, name, value) => writer.WriteNumber(name, value));
        Put<double>((writer, name, value) => writer.WriteNumber(name, value));
        Put<decimal>((writer, name, value) => writer.WriteNumber(name, value));
        Put<bool>((writer, name, value) => writer.WriteBoolean(name, value));
        Put<Guid>((writer, name, value) => writer.WriteString(name, value));
        Put<DateTime>((writer, name, value) => writer.WriteString(name, value));
        PutElement<int>((writer, value) => writer.WriteNumberValue(value));
        PutElement<long>((writer, value) => writer.WriteNumberValue(value));
        PutElement<double>((writer, value) => writer.WriteNumberValue(value));
        PutElement<decimal>((writer, value) => writer.WriteNumberValue(value));
        PutElement<bool>((writer, value) => writer.WriteBooleanValue(value));
        PutElement<Guid>((writer, value) => writer.WriteStringValue(value));
        PutElement<DateTime>((writer, value) => writer.WriteStringValue(value));

        if (!textFirst)
        {
            Put<string>((writer, name, value) => writer.WriteString(name, value));
            PutElement<string>((writer, value) => writer.WriteStringValue(value));
        }

        if (!leaves.HasFlag(JsonLeaves.Null))
        {
            PutNull((writer, name) => writer.WriteNull(name));
        }

        if (!leaves.HasFlag(JsonLeaves.NullElement))
        {
            PutNullElement(writer => writer.WriteNullValue());
        }

        if (!leaves.HasFlag(JsonLeaves.Item))
        {
            Item(writer => writer.WriteStartObject(), writer => writer.WriteEndObject());
        }

        if (!leaves.HasFlag(JsonLeaves.Nested))
        {
            Nested((writer, name) => writer.WriteStartObject(name), writer => writer.WriteEndObject());
        }

        if (!leaves.HasFlag(JsonLeaves.Collection))
        {
            Collection((writer, name) => writer.WriteStartArray(name), writer => writer.WriteEndArray());
        }

        if (!leaves.HasFlag(JsonLeaves.Items))
        {
            Items(writer => writer.WriteStartArray(), writer => writer.WriteEndArray());
        }
    }

    /// <summary>What the writer holds once <paramref name="write"/> is done with it.</summary>
    public static string Text(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>One item as JSON.</summary>
    public string Json<TSource>(TSource item) => Text(writer => Mapper.Write(item, To(writer)));

    /// <summary>Every item of a sequence as JSON.</summary>
    public string JsonAll<TSource>(TSource items) => Text(writer => Mapper.WriteAll(items, To(writer)));
}

/// <summary>A line of a file, as the CSV target of the tests writes it.</summary>
public sealed class CsvLine
{
    public List<string> Fields { get; } = [];

    public StringBuilder Output { get; } = new();

    public override string ToString() => Output.ToString();
}

/// <summary>A CSV target: no nesting, no collections; a null is an empty field; an item is a line.</summary>
public sealed class CsvTarget : Target<CsvLine, string>
{
    public CsvTarget()
        : base(name => name)
    {
        Put<int>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<long>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<double>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<decimal>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<bool>((line, _, value) => line.Fields.Add(value ? "true" : "false"));
        Put<string>((line, _, value) => line.Fields.Add(value.IndexOf(',') >= 0 ? "\"" + value + "\"" : value));
        PutNull((line, _) => line.Fields.Add(string.Empty));
        Item(_ => { }, End);
    }

    private static void End(CsvLine line)
    {
        line.Output.Append(string.Join(",", line.Fields)).Append('\n');
        line.Fields.Clear();
    }

    /// <summary>The lines the items make.</summary>
    public string Lines<TSource>(TSource item)
    {
        CsvLine line = new();
        Mapper.Write(item, To(line));
        return line.ToString();
    }

    /// <summary>The lines every item of a sequence makes.</summary>
    public string LinesOfAll<TSource>(TSource items)
    {
        CsvLine line = new();
        Mapper.WriteAll(items, To(line));
        return line.ToString();
    }
}

/// <summary>Builds dictionaries and lists as it is written to.</summary>
public sealed class Cursor
{
    private readonly Stack<object> _open = new();

    public object? Result { get; private set; }

    public void Value(string? name, object? value)
    {
        if (_open.Count == 0)
        {
            Result = value;
        }
        else if (_open.Peek() is Dictionary<string, object?> dictionary)
        {
            dictionary[name!] = value;
        }
        else
        {
            ((List<object?>)_open.Peek()).Add(value);
        }
    }

    public void Begin(string? name, object container)
    {
        Value(name, container);
        _open.Push(container);
    }

    public void End() => _open.Pop();
}

/// <summary>A dictionary target: every value goes in as an object; objects and collections nest.</summary>
public sealed class DictionaryTarget : Target<Cursor, string>
{
    public DictionaryTarget()
        : base(name => name)
    {
        Put<object>((cursor, name, value) => cursor.Value(name, value));
        PutNull((cursor, name) => cursor.Value(name, null));
        PutElement<object>((cursor, value) => cursor.Value(null, value));
        PutNullElement(cursor => cursor.Value(null, null));
        Item(cursor => cursor.Begin(null, new Dictionary<string, object?>()), cursor => cursor.End());
        Nested((cursor, name) => cursor.Begin(name, new Dictionary<string, object?>()), cursor => cursor.End());
        Collection((cursor, name) => cursor.Begin(name, new List<object?>()), cursor => cursor.End());
        Items(cursor => cursor.Begin(null, new List<object?>()), cursor => cursor.End());
    }

    /// <summary>One item as the dictionaries and lists it makes.</summary>
    public object? Made<TSource>(TSource item)
    {
        Cursor cursor = new();
        Mapper.Write(item, To(cursor));
        return cursor.Result;
    }
}

/// <summary>
/// A target whose puts are chosen when it is made, in the order given, and
/// each says which it is: to see which put a value goes to.
/// </summary>
public sealed class ChosenTarget : Target<StringBuilder, string>
{
    public ChosenTarget(params string[] puts)
        : base(name => name)
    {
        foreach (string put in puts)
        {
            switch (put)
            {
                case "int":
                    Put<int>((writer, name, value) => writer.Append(name).Append(":int ").Append(value).Append(';'));
                    PutElement<int>((writer, value) => writer.Append("int ").Append(value).Append(';'));
                    break;

                case "long":
                    Put<long>((writer, name, value) => writer.Append(name).Append(":long ").Append(value).Append(';'));
                    break;

                case "double":
                    Put<double>((writer, name, value) => writer.Append(name).Append(":double ").Append(value.ToString(CultureInfo.InvariantCulture)).Append(';'));
                    break;

                case "decimal":
                    Put<decimal>((writer, name, value) => writer.Append(name).Append(":decimal ").Append(value.ToString(CultureInfo.InvariantCulture)).Append(';'));
                    break;

                case "ushort":
                    Put<ushort>((writer, name, value) => writer.Append(name).Append(":ushort ").Append(value).Append(';'));
                    break;

                case "short":
                    Put<short>((writer, name, value) => writer.Append(name).Append(":short ").Append(value).Append(';'));
                    break;

                case "string":
                    Put<string>((writer, name, value) => writer.Append(name).Append(":string ").Append(value).Append(';'));
                    PutElement<string>((writer, value) => writer.Append("string ").Append(value).Append(';'));
                    break;

                case "object":
                    Put<object>((writer, name, value) => writer.Append(name).Append(":object ").Append(value).Append(';'));
                    PutElement<object>((writer, value) => writer.Append("object ").Append(value).Append(';'));
                    break;

                default:
                    throw new ArgumentException(put);
            }
        }

        Item(writer => writer.Append('{'), writer => writer.Append('}'));
    }

    /// <summary>One item as the puts that took its values say.</summary>
    public string Text<TSource>(TSource item)
    {
        StringBuilder writer = new();
        Mapper.Write(item, To(writer));
        return writer.ToString();
    }
}
