using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The writes of enums as names, as <see cref="System.Text.Json.Serialization.JsonStringEnumConverter"/>
/// writes them: the name of a defined value, the names of a combination of
/// flags joined by a comma and a space, and the number of a value that has no
/// name.
/// </summary>
internal static class JsonEnums
{
    private static readonly MethodInfo NamedMethod = typeof(JsonEnums).GetMethod(nameof(WriteNamed), BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly MethodInfo ElementMethod = typeof(JsonEnums).GetMethod(nameof(WriteElement), BindingFlags.Static | BindingFlags.NonPublic)!;

    /// <summary>The put of an enum under a name; null for any other type.</summary>
    public static Delegate? Named(Type type)
        => type.IsEnum
            ? NamedMethod.MakeGenericMethod(type).CreateDelegate(typeof(Action<,,>).MakeGenericType(typeof(Utf8JsonWriter), typeof(JsonEncodedText), type))
            : null;

    /// <summary>The put of an enum without a name; null for any other type.</summary>
    public static Delegate? NamedElement(Type type)
        => type.IsEnum
            ? ElementMethod.MakeGenericMethod(type).CreateDelegate(typeof(Action<,>).MakeGenericType(typeof(Utf8JsonWriter), type))
            : null;

    private static void WriteNamed<T>(Utf8JsonWriter writer, JsonEncodedText name, T value)
        where T : struct, Enum
    {
        if (Text(value) is { } text)
        {
            writer.WriteString(name, text);
        }
        else if (Held<T>.Unsigned)
        {
            writer.WriteNumber(name, System.Convert.ToUInt64(value, null));
        }
        else
        {
            writer.WriteNumber(name, System.Convert.ToInt64(value, null));
        }
    }

    private static void WriteElement<T>(Utf8JsonWriter writer, T value)
        where T : struct, Enum
    {
        if (Text(value) is { } text)
        {
            writer.WriteStringValue(text);
        }
        else if (Held<T>.Unsigned)
        {
            writer.WriteNumberValue(System.Convert.ToUInt64(value, null));
        }
        else
        {
            writer.WriteNumberValue(System.Convert.ToInt64(value, null));
        }
    }

    /// <summary>
    /// The text of the value, or null where it is a number: a value with no name is formatted as its
    /// number, and a name starts with a letter or an underscore, as a number does not: it starts with a digit or with the
    /// sign of the thread's culture, which need not be a hyphen. Flags that name some of the bits and
    /// not all (<c>Read, 8</c>) are text, as the converter writes them.
    /// </summary>
    private static string? Text<T>(T value)
        where T : struct, Enum
    {
        string text = value.ToString();
        return text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_' || char.GetUnicodeCategory(text[0]) == UnicodeCategory.LetterNumber) ? text : null;
    }

    /// <summary>What is known of an enum type, found once.</summary>
    private static class Held<T>
        where T : struct, Enum
    {
        public static readonly bool Unsigned = Type.GetTypeCode(Enum.GetUnderlyingType(typeof(T)))
            is TypeCode.Byte or TypeCode.UInt16 or TypeCode.UInt32 or TypeCode.UInt64;
    }
}
