using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// Writes objects as JSON: a <see cref="Target{TWriter, TName}"/> whose writer
/// is a <see cref="Utf8JsonWriter"/>. An object is a JSON object, a collection
/// an array, and the values are written as <see cref="JsonSerializer"/> writes
/// them, so that for the models it knows the text is the same.
/// </summary>
/// <remarks>
/// <para>
/// The source decides what is written and under which name: members of a
/// class, the columns of a reader or a table, the entries of a dictionary. The
/// naming policy changes the names of members and columns; the keys of a
/// dictionary are data and are written as they are, as <see cref="JsonSerializer"/>
/// writes them: a string, or the text of a number, a date, an enum and the other keys that have one. A member with <c>[JsonPropertyName]</c> is written under exactly that
/// name, and one with <c>[JsonIgnore]</c> is left out.
/// </para>
/// <para>
/// An enum is its number, unless the target was made with names, and then its name
/// as <see cref="System.Text.Json.Serialization.JsonStringEnumConverter"/> writes it. A member that is null is
/// <c>null</c>, unless the target was made to leave it out; a null element of an
/// array and a null entry of a dictionary are always written. A <see cref="JsonElement"/>
/// is written as it is.
/// </para>
/// <para>
/// The encoder given to the constructor escapes names, and the values of the
/// outputs that make a writer of their own (<see cref="Json.ToText"/>,
/// <see cref="Json.ToUtf8"/> and those that take a stream or a buffer writer).
/// A writer a caller makes, for <see cref="Target{TWriter, TName}.To"/>, has the
/// encoder of its own options: the names have been encoded by the target's.
/// </para>
/// <para>
/// The class is not sealed: derive from it and register what the target does
/// not know with <c>Put</c> and <c>PutElement</c> in the constructor. Make one
/// instance and keep it; <see cref="Default"/> and <see cref="Web"/> are ready.
/// </para>
/// </remarks>
[JsonTextKeys]
public class JsonTarget : Target<Utf8JsonWriter, JsonEncodedText>
{
    private readonly JsonWriterOptions _options;
    private readonly JavaScriptEncoder? _encoder;

    /// <summary>The outputs that give text and a new array: one each, made when first wanted, as they keep nothing of a call.</summary>
    private JsonTextOutput? _text;
    private JsonUtf8Output? _utf8;

    /// <summary>Names as they are, numbers for enums, nulls written, the default encoder, 1,000 levels.</summary>
    public JsonTarget()
        : this(null)
    {
    }

    /// <summary>A target with the options of its own.</summary>
    /// <param name="naming">Changes each name of a member or a column before it is written; null leaves them as they are. The keys of a dictionary are not changed.</param>
    /// <param name="enumNames">True to write an enum as its name; false for its number.</param>
    /// <param name="omitNulls">True to leave out a member that is null; the null elements of an array and the null entries of a dictionary are still written.</param>
    /// <param name="encoder">What escapes names and values; null for <see cref="JavaScriptEncoder.Default"/>.</param>
    /// <param name="maxDepth">
    /// How many objects, arrays and dictionaries may be inside one another in an item that is written, the
    /// item included: 1,000 unless another number is given. The array that
    /// <see cref="Mapper.WriteAll{TSource, TResult}"/> writes around its items is no level. An item that goes
    /// deeper, which a graph with a cycle always does, fails with an <see cref="InvalidOperationException"/>
    /// before anything of the level beyond the limit is written. The writers the outputs of
    /// <see cref="Json"/> make allow what the target allows; a writer a caller makes keeps the
    /// <see cref="JsonWriterOptions.MaxDepth"/> of its own options.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDepth"/> is less than 1.</exception>
    public JsonTarget(JsonNamingPolicy? naming, bool enumNames = false, bool omitNulls = false, JavaScriptEncoder? encoder = null, int maxDepth = 1_000)
        : base(Namer(naming, encoder), name => Encoded(name, encoder), maxDepth)
    {
        // The writer counts the array around the items of WriteAll as a level and the target does not: one more
        // for the writer, so that the limit a caller meets is the target's, with the target's message.
        _options = new JsonWriterOptions { Encoder = encoder, MaxDepth = maxDepth == int.MaxValue ? maxDepth : maxDepth + 1 };
        _encoder = encoder;

        Numbers();
        Texts();
        Strings();

        if (enumNames)
        {
            Put(JsonEnums.Named);
            PutElement(JsonEnums.NamedElement);
        }

        PutNull(static (writer, name) => writer.WriteNull(name), members: !omitNulls);

        PutNullElement(static writer => writer.WriteNullValue());
        Item(static writer => writer.WriteStartObject(), static writer => writer.WriteEndObject());
        Nested(static (writer, name) => writer.WriteStartObject(name), static writer => writer.WriteEndObject());
        Collection(static (writer, name) => writer.WriteStartArray(name), static writer => writer.WriteEndArray());
        Items(static writer => writer.WriteStartArray(), static writer => writer.WriteEndArray());
    }

    /// <summary>The target with no options: names as they are, enums as numbers, nulls written.</summary>
    public static JsonTarget Default { get; } = new();

    /// <summary>The target with camel case names, as <see cref="JsonSerializerDefaults.Web"/> writes them.</summary>
    public static JsonTarget Web { get; } = new(JsonNamingPolicy.CamelCase);

    /// <summary>
    /// The options of the writers the target's outputs make: the target's encoder, and a limit on depth
    /// that is one level more than the target's own.
    /// </summary>
    internal JsonWriterOptions WriterOptions => _options;

    /// <summary>The output of <see cref="Json.ToText"/> for this target.</summary>
    internal JsonTextOutput TextOutput => _text ??= new JsonTextOutput(this);

    /// <summary>The output of <see cref="Json.ToUtf8"/> for this target.</summary>
    internal JsonUtf8Output Utf8Output => _utf8 ??= new JsonUtf8Output(this);

    /// <summary>Whether the member is written: not one that <c>[JsonIgnore]</c> leaves out.</summary>
    protected override bool Includes(MemberInfo member) => !JsonAttributes.Ignored(member, reading: false);

    /// <summary>The name of the member: the one <c>[JsonPropertyName]</c> gives, exactly, else the name function's.</summary>
    protected override JsonEncodedText NameOf(MemberInfo member, string name)
        => JsonAttributes.Name(member) is { } exact ? Encoded(exact, _encoder) : base.NameOf(member, name);

    /// <summary>
    /// Lets go of a writer after a failure: what it still holds is dropped, not sent on, so that the
    /// failure that is thrown is the one that happened and not one of a stream that is gone. Disposing
    /// flushes where the writer writes to, which it is taken from first: a stream may be one that is only awaited.
    /// </summary>
    internal static void Abandon(Utf8JsonWriter writer)
    {
        try
        {
            writer.Reset(Stream.Null);
            writer.Dispose();
        }
        catch (Exception)
        {
            // Nothing is left to send; the failure being thrown is the one to keep.
        }
    }

    private static Func<string, JsonEncodedText> Namer(JsonNamingPolicy? naming, JavaScriptEncoder? encoder)
        => name => Encoded(naming?.ConvertName(name) ?? name, encoder);

    /// <summary>A name as JSON text. A lone surrogate, which a dictionary key can hold, is written as U+FFFD, as <see cref="JsonSerializer"/> does.</summary>
    private static JsonEncodedText Encoded(string name, JavaScriptEncoder? encoder)
    {
        try
        {
            return JsonEncodedText.Encode(name, encoder);
        }
        catch (ArgumentException)
        {
            return JsonEncodedText.Encode(WithoutLoneSurrogates(name), encoder);
        }
    }

    private static string WithoutLoneSurrogates(string text)
    {
        char[] characters = text.ToCharArray();

        for (int i = 0; i < characters.Length; i++)
        {
            if (char.IsHighSurrogate(characters[i]) && i + 1 < characters.Length && char.IsLowSurrogate(characters[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(characters[i]))
            {
                characters[i] = '\uFFFD';
            }
        }

        return new string(characters);
    }

    /// <summary>The numbers, and what is a number in text, each named and as an element.</summary>
    private void Numbers()
    {
        Put<bool>(static (writer, name, value) => writer.WriteBoolean(name, value));
        Put<byte>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<sbyte>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<short>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<ushort>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<int>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<uint>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<long>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<ulong>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<float>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<double>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<decimal>(static (writer, name, value) => writer.WriteNumber(name, value));

        PutElement<bool>(static (writer, value) => writer.WriteBooleanValue(value));
        PutElement<byte>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<sbyte>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<short>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<ushort>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<int>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<uint>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<long>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<ulong>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<float>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<double>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<decimal>(static (writer, value) => writer.WriteNumberValue(value));

#if NET
        Put<Half>(static (writer, name, value) => WriteNumber(writer, name, value));
        Put<Int128>(static (writer, name, value) => WriteNumber(writer, name, value));
        Put<UInt128>(static (writer, name, value) => WriteNumber(writer, name, value));
        PutElement<Half>(static (writer, value) => WriteNumberValue(writer, value));
        PutElement<Int128>(static (writer, value) => WriteNumberValue(writer, value));
        PutElement<UInt128>(static (writer, value) => WriteNumberValue(writer, value));
#endif
    }

#if NET
    /// <summary>A number the writer has no method for, under a name: its digits in the invariant culture, as <see cref="JsonSerializer"/> writes it.</summary>
    private static void WriteNumber<T>(Utf8JsonWriter writer, JsonEncodedText name, T value)
        where T : struct, IFormattable
    {
        writer.WritePropertyName(name);
        WriteNumberValue(writer, value);
    }

    /// <summary>A number the writer has no method for: its digits in the invariant culture. A half that is NaN or infinite fails as a float does.</summary>
    private static void WriteNumberValue<T>(Utf8JsonWriter writer, T value)
        where T : struct, IFormattable
    {
        if (value is Half half && !Half.IsFinite(half))
        {
            writer.WriteNumberValue((double)half);
            return;
        }

        writer.WriteRawValue(value.ToString(null, CultureInfo.InvariantCulture), skipInputValidation: true);
    }
#endif

    /// <summary>The values that are JSON strings in the form <see cref="JsonSerializer"/> gives them, and a <see cref="JsonElement"/> as it is.</summary>
    private void Texts()
    {
        Put<Guid>(static (writer, name, value) => writer.WriteString(name, value));
        Put<DateTime>(static (writer, name, value) => writer.WriteString(name, value));
        Put<DateTimeOffset>(static (writer, name, value) => writer.WriteString(name, value));
        Put<TimeSpan>(static (writer, name, value) => writer.WriteString(name, Duration(value)));
        Put<byte[]>(static (writer, name, value) => writer.WriteBase64String(name, value));
        Put<char>(static (writer, name, value) => writer.WriteString(name, value.ToString()));
        Put<JsonElement>(static (writer, name, value) =>
        {
            writer.WritePropertyName(name);
            value.WriteTo(writer);
        });

        PutElement<Guid>(static (writer, value) => writer.WriteStringValue(value));
        PutElement<DateTime>(static (writer, value) => writer.WriteStringValue(value));
        PutElement<DateTimeOffset>(static (writer, value) => writer.WriteStringValue(value));
        PutElement<TimeSpan>(static (writer, value) => writer.WriteStringValue(Duration(value)));
        PutElement<byte[]>(static (writer, value) => writer.WriteBase64StringValue(value));
        PutElement<char>(static (writer, value) => writer.WriteStringValue(value.ToString()));
        PutElement<JsonElement>(static (writer, value) => value.WriteTo(writer));

#if NET
        Put<DateOnly>(static (writer, name, value) => writer.WriteString(name, value.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)));
        Put<TimeOnly>(static (writer, name, value) => writer.WriteString(name, Duration(value.ToTimeSpan())));
        PutElement<DateOnly>(static (writer, value) => writer.WriteStringValue(value.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)));
        PutElement<TimeOnly>(static (writer, value) => writer.WriteStringValue(Duration(value.ToTimeSpan())));
#endif

        // An address, a version and the other types that are their text, and what derives from one.
        Put(JsonTexts.Named);
        PutElement(JsonTexts.Element);
    }

    private void Strings()
    {
        Put<string>(static (writer, name, value) => writer.WriteString(name, value));
        PutElement<string>(static (writer, value) => writer.WriteStringValue(value));
    }

    /// <summary>A duration as <see cref="JsonSerializer"/> writes it: the constant format, <c>[-][d.]hh:mm:ss[.fffffff]</c>.</summary>
    private static string Duration(TimeSpan value) => value.ToString("c", CultureInfo.InvariantCulture);
}

/// <summary>The names a <see cref="JsonTarget"/> gives numbers and dates that are keys: a plus sign is written as it is, as <see cref="JsonSerializer"/> writes it there.</summary>
internal sealed class JsonTextKeysAttribute : TextKeysAttribute
{
    public override object PlainName(string text) => JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
}
