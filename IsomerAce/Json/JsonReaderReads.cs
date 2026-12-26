using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>A read of one value of type <typeparamref name="T"/>, with the reader on its first token; it leaves the reader on the last.</summary>
/// <typeparam name="T">What is read.</typeparam>
/// <param name="reader">The reader.</param>
internal delegate T JsonRead<T>(ref Utf8JsonReader reader);

/// <summary>Whether the value the reader is on is JSON null.</summary>
/// <param name="reader">The reader.</param>
internal delegate bool JsonIsNull(ref Utf8JsonReader reader);

/// <summary>Passes over the value the reader is on.</summary>
/// <param name="reader">The reader.</param>
internal delegate void JsonSkip(ref Utf8JsonReader reader);

/// <summary>Null when the value the reader is on is of the kind that is wanted; otherwise what is wrong with it.</summary>
/// <param name="reader">The reader.</param>
internal delegate string? JsonBegin(ref Utf8JsonReader reader);

/// <summary>Moves to the next member of an object that has a name among <paramref name="names"/>.</summary>
/// <param name="reader">The reader.</param>
/// <param name="names">The names that are read.</param>
/// <param name="previous">What this returned last for the object, -1 at first.</param>
internal delegate int JsonNextMember(ref Utf8JsonReader reader, JsonNames names, int previous);

/// <summary>Moves to the next element of an array; false at its end.</summary>
/// <param name="reader">The reader.</param>
internal delegate bool JsonNextItem(ref Utf8JsonReader reader);

/// <summary>Moves to the next property of an object and gives its name; null at the end of the object.</summary>
/// <param name="reader">The reader.</param>
internal delegate string? JsonNextEntry(ref Utf8JsonReader reader);

/// <summary>
/// The reads of single values of the reader source of <see cref="JsonSource"/>: the same values as
/// <see cref="JsonReads"/> reads from an element, read from the reader, with the same results.
/// </summary>
internal static class JsonReaderReads
{
#if NET
    private static readonly string[] TimeFormats =
    [
        "H:m", "H:m:s", "H:m:s.f", "H:m:s.ff", "H:m:s.fff", "H:m:s.ffff", "H:m:s.fffff", "H:m:s.ffffff", "H:m:s.fffffff",
    ];
#endif

    public static bool Boolean(ref Utf8JsonReader reader) => reader.GetBoolean();

    public static int Int32(ref Utf8JsonReader reader) => reader.GetInt32();

    public static long Int64(ref Utf8JsonReader reader) => reader.GetInt64();

#if NETSTANDARD2_0
    /// <summary>
    /// The double nearest to the digits. System.Text.Json can be one step off on .NET Framework, and reads "-0" as a
    /// positive zero there; what it has no number for (a number too large, a token that is none) is still its to say.
    /// </summary>
    public static double Double(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.Number && FloatingPointParsing.TryParse(NumberBytes(ref reader), NumberStyles.Float, out double number)
            ? !double.IsInfinity(number) ? number : TooLarge(ref reader, reader.GetDouble())
            : reader.GetDouble();

    /// <summary>As <see cref="Double"/>, for a float.</summary>
    public static float Single(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.Number && FloatingPointParsing.TryParse(NumberBytes(ref reader), NumberStyles.Float, out float number)
            ? !float.IsInfinity(number) ? number : (float)TooLarge(ref reader, reader.GetSingle())
            : reader.GetSingle();

    /// <summary>
    /// What System.Text.Json gives for a number that is too large: an infinity, or a failure of its own, depending on the
    /// runtime. Where that reads the largest number for one just beyond it, this fails.
    /// </summary>
    private static double TooLarge(ref Utf8JsonReader reader, double read)
        => double.IsInfinity(read) ? read : throw JsonReads.OutOfRange(Digits(ref reader));

    private static ReadOnlySpan<byte> NumberBytes(ref Utf8JsonReader reader) => reader.HasValueSequence ? BuffersExtensions.ToArray(reader.ValueSequence) : reader.ValueSpan;
#else
    /// <summary>How many characters a number may have for System.Text.Json to be asked for it: of one with more it reads some a step beside the nearest.</summary>
    public const int ExactDouble = 17, ExactSingle = 9;

    /// <summary>The double nearest to the digits.</summary>
    public static double Double(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.Number && !reader.HasValueSequence && reader.ValueSpan.Length > ExactDouble
            ? double.Parse(reader.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture)
            : reader.GetDouble();

    /// <summary>The float nearest to the digits.</summary>
    public static float Single(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.Number && !reader.HasValueSequence && reader.ValueSpan.Length > ExactSingle
            ? float.Parse(reader.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture)
            : reader.GetSingle();
#endif

    public static decimal Decimal(ref Utf8JsonReader reader) => reader.GetDecimal();

    public static uint UInt32(ref Utf8JsonReader reader) => reader.GetUInt32();

    public static ulong UInt64(ref Utf8JsonReader reader) => reader.GetUInt64();

    public static short Int16(ref Utf8JsonReader reader) => reader.GetInt16();

    public static ushort UInt16(ref Utf8JsonReader reader) => reader.GetUInt16();

    public static byte Byte(ref Utf8JsonReader reader) => reader.GetByte();

    public static sbyte SByte(ref Utf8JsonReader reader) => reader.GetSByte();

    public static string String(ref Utf8JsonReader reader) => reader.GetString()!;

    public static Guid Guid(ref Utf8JsonReader reader) => reader.GetGuid();

    public static DateTime DateTime(ref Utf8JsonReader reader) => reader.GetDateTime();

    public static DateTimeOffset DateTimeOffset(ref Utf8JsonReader reader) => reader.GetDateTimeOffset();

    public static byte[] Bytes(ref Utf8JsonReader reader) => reader.GetBytesFromBase64();

    public static char Character(ref Utf8JsonReader reader)
    {
        string text = reader.GetString()!;

        return text.Length == 1
            ? text[0]
            : throw new FormatException($"A char is read from a JSON string of one character, and this one has {text.Length}.");
    }

    public static TimeSpan Duration(ref Utf8JsonReader reader)
    {
        string text = reader.GetString()!;

        return text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1]))
            ? throw new FormatException($"'{text}' has white space around it, which a duration does not have.")
            : TimeSpan.ParseExact(text, "c", CultureInfo.InvariantCulture);
    }

#if NET
    public static DateOnly Date(ref Utf8JsonReader reader) => DateOnly.ParseExact(reader.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static TimeOnly Time(ref Utf8JsonReader reader)
        => TimeOnly.ParseExact(reader.GetString()!, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None);
#endif

    public static IntPtr Pointer(ref Utf8JsonReader reader) => new(reader.GetInt64());

    public static UIntPtr UnsignedPointer(ref Utf8JsonReader reader) => new(reader.GetUInt64());

    public static BigInteger Big(ref Utf8JsonReader reader)
        => BigInteger.Parse(Digits(ref reader), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

#if NET
    public static System.Half Half(ref Utf8JsonReader reader)
    {
        double number = reader.GetDouble();
        System.Half half = (System.Half)number;

        return System.Half.IsInfinity(half) && !double.IsInfinity(number)
            ? throw new FormatException($"{Digits(ref reader)} is out of the range of a Half.")
            : half;
    }

    public static Int128 Wide(ref Utf8JsonReader reader)
        => Int128.Parse(Digits(ref reader), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    public static UInt128 UnsignedWide(ref Utf8JsonReader reader)
    {
        string digits = Digits(ref reader);

        return digits == "-0" ? UInt128.Zero : UInt128.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
    }
#endif

    /// <summary>The value as a document element of its own: what the reader holds is not kept.</summary>
    public static JsonElement Element(ref Utf8JsonReader reader)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        return document.RootElement.Clone();
    }

    /// <summary>The value as an element, as an object.</summary>
    public static object ElementAsObject(ref Utf8JsonReader reader) => Element(ref reader);

    /// <summary>Whether the value is JSON null.</summary>
    public static bool IsNull(ref Utf8JsonReader reader) => reader.TokenType == JsonTokenType.Null;

    /// <summary>Passes over the value, whose last token is where the reader stops.</summary>
    public static void Skip(ref Utf8JsonReader reader) => reader.Skip();

    /// <summary>The kind of a JSON value, for a message, by the token it starts with.</summary>
    public static string KindName(JsonTokenType token) => token switch
    {
        JsonTokenType.StartObject => "object",
        JsonTokenType.StartArray => "array",
        JsonTokenType.String => "string",
        JsonTokenType.Number => "number",
        JsonTokenType.True or JsonTokenType.False => "boolean",
        JsonTokenType.Null => "null",
        _ => token.ToString(),
    };

    /// <summary>The number the reader is on, as written; the reader says what is wrong with any other token.</summary>
    public static string Digits(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.Number)
        {
            throw new InvalidOperationException($"Cannot get the value of a token type '{reader.TokenType}' as a number.");
        }

        return Encoding.UTF8.GetString(reader.ValueSpan.ToArray());
    }

    /// <summary>
    /// An enum from a JSON number, which is its number, or a JSON string, which
    /// is one of its names in any case. A string that holds a number is refused.
    /// </summary>
    public static TEnum Enumeration<TEnum>(ref Utf8JsonReader reader) where TEnum : struct, Enum
    {
        if (reader.TokenType == JsonTokenType.Number)
        {
            return FromNumber<TEnum>(ref reader);
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new InvalidOperationException(
                $"{typeof(TEnum).Name} is read from a JSON number or a JSON string, and this is a JSON {reader.TokenType switch { JsonTokenType.True => "true", JsonTokenType.False => "false", var other => KindName(other) }}.");
        }

        string text = reader.GetString()!;

        if (HoldsNumber(text))
        {
            throw new FormatException($"'{text}' is a number written as text. Give {typeof(TEnum).Name} as a JSON number, or by the name of a member.");
        }

        return Enum.TryParse(text, ignoreCase: true, out TEnum value)
            ? value
            : throw new FormatException($"'{text}' is not the name of a member of {typeof(TEnum).Name}.");
    }

    private static TEnum FromNumber<TEnum>(ref Utf8JsonReader reader) where TEnum : struct, Enum
    {
        switch (Type.GetTypeCode(typeof(TEnum)))
        {
            case TypeCode.SByte:
                sbyte signedByte = reader.GetSByte();
                return Unsafe.As<sbyte, TEnum>(ref signedByte);
            case TypeCode.Byte:
                byte unsignedByte = reader.GetByte();
                return Unsafe.As<byte, TEnum>(ref unsignedByte);
            case TypeCode.Int16:
                short signedShort = reader.GetInt16();
                return Unsafe.As<short, TEnum>(ref signedShort);
            case TypeCode.UInt16:
                ushort unsignedShort = reader.GetUInt16();
                return Unsafe.As<ushort, TEnum>(ref unsignedShort);
            case TypeCode.UInt32:
                uint unsignedInt = reader.GetUInt32();
                return Unsafe.As<uint, TEnum>(ref unsignedInt);
            case TypeCode.Int64:
                long signedLong = reader.GetInt64();
                return Unsafe.As<long, TEnum>(ref signedLong);
            case TypeCode.UInt64:
                ulong unsignedLong = reader.GetUInt64();
                return Unsafe.As<ulong, TEnum>(ref unsignedLong);
            default:
                int signedInt = reader.GetInt32();
                return Unsafe.As<int, TEnum>(ref signedInt);
        }
    }

    /// <summary>Whether any of the names in the text, which may be a list of names for flags, is a number.</summary>
    private static bool HoldsNumber(string text)
    {
        bool starting = true;

        foreach (char character in text)
        {
            if (character == ',')
            {
                starting = true;
            }
            else if (starting && !char.IsWhiteSpace(character))
            {
                if (char.IsDigit(character) || character is '-' or '+')
                {
                    return true;
                }

                starting = false;
            }
        }

        return false;
    }

    /// <summary>What a member's start says about an object: null when it is one, else what the value is.</summary>
    public static string? BeginObject(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.StartObject ? null : $"A JSON object is wanted, and this is a JSON {KindName(reader.TokenType)}.";

    /// <summary>Null when the value is an array, else what it is.</summary>
    public static string? BeginArray(ref Utf8JsonReader reader)
        => reader.TokenType == JsonTokenType.StartArray ? null : $"A JSON array is wanted, and this is a JSON {KindName(reader.TokenType)}.";

    /// <summary>Moves to the next element of an array: true on the first token of it, false on the end of the array.</summary>
    public static bool NextItem(ref Utf8JsonReader reader)
    {
        reader.Read();
        return reader.TokenType != JsonTokenType.EndArray;
    }

    /// <summary>Moves to the next property of an object: its name, with the reader on the first token of its value; null on the end of the object.</summary>
    public static string? NextEntry(ref Utf8JsonReader reader)
    {
        reader.Read();

        if (reader.TokenType == JsonTokenType.EndObject)
        {
            return null;
        }

        string key = reader.GetString()!;
        reader.Read();
        return key;
    }

    /// <summary>Moves to the next property of an object that is one of <paramref name="names"/>, passing over the others.</summary>
    public static int NextMember(ref Utf8JsonReader reader, JsonNames names, int previous)
    {
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return -1;
            }

            int place = names.Find(ref reader, previous);
            reader.Read();

            if (place >= 0)
            {
                return place;
            }

            reader.Skip();
        }

        throw new JsonException("The JSON ends inside an object.");
    }
}
