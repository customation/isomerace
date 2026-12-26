using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The types that are their text (<see cref="TextTypes"/>) as JSON strings, both ways: what
/// <see cref="JsonTarget"/> writes one with, also one of a class derived from such a type, and what the
/// sources read one with. And the integers the writer has no method for, which are written as JSON numbers. A conversion the caller registered for a type comes before its text, except for an
/// address and a version, which are always written as and read from their text.
/// </summary>
internal static class JsonTexts
{
    /// <summary>What <see cref="JsonTarget"/> writes as one value: a type that is converted to one of these is written as that.</summary>
    private static readonly HashSet<Type> Written =
    [
        typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
        typeof(float), typeof(double), typeof(decimal), typeof(string), typeof(char), typeof(Guid), typeof(DateTime), typeof(DateTimeOffset),
        typeof(TimeSpan), typeof(byte[]), typeof(JsonElement),
#if NET
        typeof(Half), typeof(Int128), typeof(UInt128), typeof(DateOnly), typeof(TimeOnly),
#endif
    ];

    /// <summary>What writes the digits of an integer the writer has no method for.</summary>
    private static readonly Dictionary<Type, Delegate> Integers = new()
    {
        [typeof(IntPtr)] = new Action<Utf8JsonWriter, IntPtr>(static (writer, value) => writer.WriteNumberValue(value.ToInt64())),
        [typeof(UIntPtr)] = new Action<Utf8JsonWriter, UIntPtr>(static (writer, value) => writer.WriteNumberValue(value.ToUInt64())),
        [typeof(BigInteger)] = new Action<Utf8JsonWriter, BigInteger>(
            static (writer, value) => writer.WriteRawValue(value.ToString(CultureInfo.InvariantCulture), skipInputValidation: true)),
    };

    /// <summary>What writes a <paramref name="type"/> under a name; null for a type that is not its text.</summary>
    [AskedLast]
    public static Delegate? Named(Type type)
        => !IsWritten(type) ? null : Make(nameof(Put), type, typeof(Action<,,>).MakeGenericType(typeof(Utf8JsonWriter), typeof(JsonEncodedText), type));

    /// <summary>What writes a <paramref name="type"/> without a name; null for a type that is not its text.</summary>
    [AskedLast]
    public static Delegate? Element(Type type)
        => !IsWritten(type) ? null : Make(nameof(PutElement), type, typeof(Action<,>).MakeGenericType(typeof(Utf8JsonWriter), type));

    /// <summary>What reads a <paramref name="type"/> from an element; null for a type that text is not read into.</summary>
    public static Delegate? Conversion(Type type)
        => !IsRead(type) ? null
            : TextTypes.Reader(type) is { } read ? (Delegate)Invoke(nameof(ElementRead), type, read)
#if !NET
            : Runtime(nameof(JsonRuntimeTypes.FromText), type) is { } text ? (Delegate)Invoke(nameof(ElementTime), type, text)
            : Runtime(nameof(JsonRuntimeTypes.FromDigits), type) is { } digits ? (Delegate)Invoke(nameof(ElementDigits), type, digits)
#endif
            : null;

    /// <summary>What reads a <paramref name="type"/> from the reader; null for a type that text is not read into.</summary>
    public static Delegate? Reader(Type type)
        => !IsRead(type) ? null
            : TextTypes.Reader(type) is { } read ? (Delegate)Invoke(nameof(ReaderRead), type, read)
#if !NET
            : Runtime(nameof(JsonRuntimeTypes.FromText), type) is { } text ? (Delegate)Invoke(nameof(ReaderText), type, text)
            : Runtime(nameof(JsonRuntimeTypes.FromDigits), type) is { } digits ? (Delegate)Invoke(nameof(ReaderDigits), type, digits)
#endif
            : null;

    /// <summary>Whether a <paramref name="type"/> is written as its text: not one that the caller converts to something the target writes.</summary>
    private static bool IsWritten(Type type) => IsText(type) && (IsAlwaysText(type) || !TextTypes.IsConvertedTo(type, Written));

    /// <summary>Whether a <paramref name="type"/> is read from its text by the source: not one that the caller makes from text or from the element.</summary>
    private static bool IsRead(Type type)
        => IsAlwaysText(type) || !(TextTypes.IsConverted(typeof(string), type) || TextTypes.IsConverted(typeof(JsonElement), type));

    /// <summary>
    /// Whether a <paramref name="type"/> that has a text here is read by what the caller registered: from its text or from the element,
    /// unless the source has a read for exactly the type.
    /// </summary>
    public static bool IsCallers(Type type) => !type.IsEnum && !Written.Contains(type) && !IsRead(type);

#if NET
    private static bool IsText(Type type) => TextTypes.Of(type) is not null || Integers.ContainsKey(type);
#else
    private static bool IsText(Type type) => TextTypes.Of(type) is not null || Integers.ContainsKey(type) || Runtime(nameof(JsonRuntimeTypes.Writer), type) is not null;

    /// <summary>What <see cref="JsonRuntimeTypes"/> has for a type that this build knows by its name; null for any other type.</summary>
    private static object? Runtime(string method, Type type)
        => TextTypes.IsDateOrTime(type) || (TextTypes.IsNumber(type) && type != typeof(System.Numerics.BigInteger))
            ? typeof(JsonRuntimeTypes).GetMethod(method)!.MakeGenericMethod(type).Invoke(null, [])
            : null;
#endif

    private static bool IsAlwaysText(Type type) => type == typeof(Uri) || type == typeof(Version);

    private static void Put<T>(Utf8JsonWriter writer, JsonEncodedText name, T value)
    {
        if (NumberWriter<T>.Write is { } write)
        {
            writer.WritePropertyName(name);
            write(writer, value);
            return;
        }

        writer.WriteString(name, TextTypes.Text(value));
    }

    private static void PutElement<T>(Utf8JsonWriter writer, T value)
    {
        if (NumberWriter<T>.Write is { } write)
        {
            write(writer, value);
            return;
        }

        writer.WriteStringValue(TextTypes.Text(value));
    }

    private static Func<JsonElement, T> ElementRead<T>(MethodInfo method) => ElementText(Function<T>(method));

    private static JsonRead<T> ReaderRead<T>(MethodInfo method) => ReaderText(Function<T>(method));

    private static Func<JsonElement, T> ElementText<T>(Func<string, T> read) => element => read(element.GetString()!);

    private static JsonRead<T> ReaderText<T>(Func<string, T> read) => (ref Utf8JsonReader reader) => read(reader.GetString()!);

#if !NET
    /// <summary>A date or a time of day from its text, or from an object with its parts.</summary>
    private static Func<JsonElement, T> ElementTime<T>(Func<string, T> read)
    {
        Func<JsonElement, T> parts = JsonRuntimeTypes.FromParts<T>();
        return element => element.ValueKind == JsonValueKind.Object ? parts(element) : read(element.GetString()!);
    }

    private static Func<JsonElement, T> ElementDigits<T>(Func<string, T> read) => element => read(JsonReads.Digits(element));

    private static JsonRead<T> ReaderDigits<T>(Func<string, T> read) => (ref Utf8JsonReader reader) => read(JsonReaderReads.Digits(ref reader));

#endif

    /// <summary>What writes a value that is not written as its text: an integer or, in a build that knows it by its name, a type of the runtime; null for any other.</summary>
    private static class NumberWriter<T>
    {
        public static readonly Action<Utf8JsonWriter, T>? Write
            = Integers.TryGetValue(typeof(T), out Delegate? write) ? (Action<Utf8JsonWriter, T>)write
#if NET
                : null;
#else
                : JsonRuntimeTypes.Writer<T>();
#endif
    }

    private static Func<string, T> Function<T>(MethodInfo method) => (Func<string, T>)method.CreateDelegate(typeof(Func<string, T>));

    private static Delegate Make(string name, Type type, Type shape) => Generic(name, type).CreateDelegate(shape);

    private static object Invoke(string name, Type type, object read) => Generic(name, type).Invoke(null, [read])!;

    private static MethodInfo Generic(string name, Type type)
        => typeof(JsonTexts).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type);
}
