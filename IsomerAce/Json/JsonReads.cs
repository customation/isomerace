using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The reads of single values that <see cref="JsonSource"/> registers: the
/// ones the <see cref="JsonElement"/> getters do not give, and enums. Each
/// throws for a value of the wrong kind, as the getters do.
/// </summary>
internal static class JsonReads
{
    /// <summary>A string of one character.</summary>
    public static char Character(JsonElement element)
    {
        string text = element.GetString()!;

        return text.Length == 1
            ? text[0]
            : throw new FormatException($"A char is read from a JSON string of one character, and this one has {text.Length}.");
    }

    /// <summary>A duration as text in the constant format, <c>[-][d.]hh:mm:ss[.fffffff]</c>, with no white space around it.</summary>
    public static TimeSpan Duration(JsonElement element)
    {
        string text = element.GetString()!;

        // The parser skips white space around the text; the serializer does not.
        return text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[text.Length - 1]))
            ? throw new FormatException($"'{text}' has white space around it, which a duration does not have.")
            : TimeSpan.ParseExact(text, "c", CultureInfo.InvariantCulture);
    }

#if NET
    private static readonly string[] TimeFormats =
    [
        "H:m", "H:m:s", "H:m:s.f", "H:m:s.ff", "H:m:s.fff", "H:m:s.ffff", "H:m:s.fffff", "H:m:s.ffffff", "H:m:s.fffffff",
    ];

    /// <summary>A date as <c>yyyy-MM-dd</c>.</summary>
    public static DateOnly Date(JsonElement element) => DateOnly.ParseExact(element.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>A time of day as <c>HH:mm:ss</c> with a fraction of up to seven digits; the seconds, and the zero in front of a number, may be left out.</summary>
    public static TimeOnly Time(JsonElement element)
        => TimeOnly.ParseExact(element.GetString()!, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None);
#endif

#if NETSTANDARD2_0
    /// <summary>The double nearest to the digits of a JSON number: see <see cref="JsonReaderReads.Double"/>.</summary>
    public static double Double(JsonElement element)
        => element.ValueKind == JsonValueKind.Number && FloatingPointParsing.Parse(element.GetRawText(), NumberStyles.Float) is double number
            ? InRange(number, element, static element => element.GetDouble())
            : element.GetDouble();

    /// <summary>As <see cref="Double"/>, for a float.</summary>
    public static float Single(JsonElement element)
        => element.ValueKind == JsonValueKind.Number && FloatingPointParsing.ParseSingle(element.GetRawText(), NumberStyles.Float) is float number
            ? (float)InRange(number, element, static element => element.GetSingle())
            : element.GetSingle();

    /// <summary>The number, unless it is too large: then the failure of System.Text.Json, or one of its own where that reads the largest number for one just beyond it.</summary>
    private static double InRange(double number, JsonElement element, Func<JsonElement, double> read)
    {
        if (!double.IsInfinity(number))
        {
            return number;
        }

        // An infinity on a runtime that has one for such a number.
        double given = read(element);
        return double.IsInfinity(given) ? given : throw OutOfRange(element.GetRawText());
    }

    /// <summary>The failure for a number that is too large for the type it is read as.</summary>
    public static FormatException OutOfRange(string digits) => new($"{digits} is out of the range of the number it is read as.");
#else
    /// <summary>A double from a JSON number: the nearest one, see <see cref="JsonReaderReads.Double"/>.</summary>
    public static double Double(JsonElement element)
#if NET9_0_OR_GREATER
        => element.ValueKind == JsonValueKind.Number && System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(element) is { Length: > JsonReaderReads.ExactDouble } digits
#else
        => element.ValueKind == JsonValueKind.Number && element.GetRawText() is { Length: > JsonReaderReads.ExactDouble } digits
#endif
            ? double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture)
            : element.GetDouble();

    /// <summary>A float from a JSON number: the nearest one.</summary>
    public static float Single(JsonElement element)
#if NET9_0_OR_GREATER
        => element.ValueKind == JsonValueKind.Number && System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(element) is { Length: > JsonReaderReads.ExactSingle } digits
#else
        => element.ValueKind == JsonValueKind.Number && element.GetRawText() is { Length: > JsonReaderReads.ExactSingle } digits
#endif
            ? float.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture)
            : element.GetSingle();
#endif

    /// <summary>A pointer-sized integer from a JSON number.</summary>
    public static IntPtr Pointer(JsonElement element) => new(element.GetInt64());

    /// <summary>An unsigned pointer-sized integer from a JSON number.</summary>
    public static UIntPtr UnsignedPointer(JsonElement element) => new(element.GetUInt64());

    /// <summary>An integer of any size from a JSON number written as digits.</summary>
    public static BigInteger Big(JsonElement element) => BigInteger.Parse(Digits(element), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

#if NET
    /// <summary>A half-precision number from a JSON number.</summary>
    public static System.Half Half(JsonElement element)
    {
        double number = element.GetDouble();
        System.Half half = (System.Half)number;

        return System.Half.IsInfinity(half) && !double.IsInfinity(number)
            ? throw new FormatException($"{element.GetRawText()} is out of the range of a Half.")
            : half;
    }

    /// <summary>A 128-bit integer from a JSON number written as digits.</summary>
    public static Int128 Wide(JsonElement element) => Int128.Parse(Digits(element), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    /// <summary>An unsigned 128-bit integer from a JSON number written as digits.</summary>
    public static UInt128 UnsignedWide(JsonElement element)
    {
        string digits = Digits(element);

        // A zero can be written with a sign, as the serializer reads it; no other negative number is an unsigned one.
        return digits == "-0" ? UInt128.Zero : UInt128.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
    }
#endif

    public static string Digits(JsonElement element)
        => element.ValueKind == JsonValueKind.Number
            ? element.GetRawText()
            : throw new InvalidOperationException($"The requested operation requires an element of type 'Number', but the target element has type '{element.ValueKind}'.");

    /// <summary>The element, apart from the document it was read from, which is disposed when the read is done.</summary>
    public static JsonElement Clone(JsonElement element) => element.Clone();

    /// <summary>The element as an object, apart from its document.</summary>
    public static object CloneAsObject(JsonElement element) => element.Clone();

    /// <summary>The kind of a JSON value, for a message.</summary>
    public static string KindName(JsonValueKind kind) => kind switch
    {
        JsonValueKind.True or JsonValueKind.False => "boolean",
        _ => kind.ToString().ToLowerInvariant(),
    };

    /// <summary>
    /// An enum from a JSON number, which is its number, or a JSON string, which
    /// is one of its names in any case. A string that holds a number is refused.
    /// </summary>
    /// <exception cref="InvalidOperationException">The element is neither a number nor a string.</exception>
    /// <exception cref="FormatException">The number does not fit the enum's type, or the text is not a name of the enum.</exception>
    public static TEnum Enumeration<TEnum>(JsonElement element) where TEnum : struct, Enum
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return FromNumber<TEnum>(element);
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException(
                $"{typeof(TEnum).Name} is read from a JSON number or a JSON string, and this is a JSON {element.ValueKind.ToString().ToLowerInvariant()}.");
        }

        string text = element.GetString()!;

        if (HoldsNumber(text))
        {
            throw new FormatException($"'{text}' is a number written as text. Give {typeof(TEnum).Name} as a JSON number, or by the name of a member.");
        }

        return Enum.TryParse(text, ignoreCase: true, out TEnum value)
            ? value
            : throw new FormatException($"'{text}' is not the name of a member of {typeof(TEnum).Name}.");
    }

    private static TEnum FromNumber<TEnum>(JsonElement element) where TEnum : struct, Enum
    {
        switch (Type.GetTypeCode(typeof(TEnum)))
        {
            case TypeCode.SByte:
                sbyte signedByte = element.GetSByte();
                return Unsafe.As<sbyte, TEnum>(ref signedByte);
            case TypeCode.Byte:
                byte unsignedByte = element.GetByte();
                return Unsafe.As<byte, TEnum>(ref unsignedByte);
            case TypeCode.Int16:
                short signedShort = element.GetInt16();
                return Unsafe.As<short, TEnum>(ref signedShort);
            case TypeCode.UInt16:
                ushort unsignedShort = element.GetUInt16();
                return Unsafe.As<ushort, TEnum>(ref unsignedShort);
            case TypeCode.UInt32:
                uint unsignedInt = element.GetUInt32();
                return Unsafe.As<uint, TEnum>(ref unsignedInt);
            case TypeCode.Int64:
                long signedLong = element.GetInt64();
                return Unsafe.As<long, TEnum>(ref signedLong);
            case TypeCode.UInt64:
                ulong unsignedLong = element.GetUInt64();
                return Unsafe.As<ulong, TEnum>(ref unsignedLong);
            default:
                int signedInt = element.GetInt32();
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
}
