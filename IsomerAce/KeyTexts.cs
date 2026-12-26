using System.Globalization;
using System.Numerics;
using System.Reflection;

namespace IsomerAce;

/// <summary>
/// Marks a target that writes a dictionary whose keys have a text (<see cref="KeyTexts"/>) as it writes one with
/// string keys: an object with the texts for names.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
internal abstract class TextKeysAttribute : Attribute
{
    /// <summary>The name for the text of a number or a date (<see cref="KeyTexts.IsPlain"/>), in which nothing has to be escaped.</summary>
    public abstract object PlainName(string text);
}

/// <summary>
/// The keys of a dictionary that have a text, and that text: numbers, a boolean, a character, a <see cref="Guid"/>,
/// dates, times and durations, enums, and the types of <see cref="TextTypes"/>. It is what the JSON serializer of the framework
/// writes for a key it knows, and what is read back as the same key.
/// </summary>
/// <remarks>
/// It uses the framework alone, as <see cref="TextTypes"/> does, except in the build for frameworks whose own
/// text of a number or a date is not enough. A class derived from a type that is its text is none of them.
/// </remarks>
internal static class KeyTexts
{
    /// <summary>What reads the text of a key, as a <c>Func&lt;string, TKey&gt;</c>.</summary>
    private static readonly Dictionary<Type, Delegate> Readers = Known(
        Make(static text => bool.Parse(text)),
        Make(static text => byte.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => sbyte.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => short.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => ushort.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => uint.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => ulong.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => new IntPtr(long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture))),
        Make(static text => new UIntPtr(ulong.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture))),
        Make(static text => BigInteger.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        Make(static text => char.Parse(text)),
        Make(static text => Guid.Parse(text)),
        Make(static text => TimeSpan.ParseExact(text, "c", CultureInfo.InvariantCulture)),
        Make(TextTypes.ReadUri),
        Make(TextTypes.ReadVersion),
        Make(TextTypes.ReadAddress),
#if NETSTANDARD2_0
        Make(Conversions.Parse<double>),
        Make(Conversions.Parse<float>),
        Make(Conversions.Parse<DateTime>),
        Make(Conversions.Parse<DateTimeOffset>));
#else
        Make(TextTypes.ReadRune),
        Make(static text => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        Make(static text => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        Make(static text => Half.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        Make(static text => Int128.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => UInt128.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)),
        Make(static text => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)),
        Make(static text => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)),
        Make(static text => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture)),
        Make(static text => TimeOnly.Parse(text, CultureInfo.InvariantCulture)));
#endif

    /// <summary>Whether keys of <paramref name="type"/> have a text. A string is its text already, and is not asked about.</summary>
    public static bool Has(Type type) => type.IsEnum || Readers.ContainsKey(type) || Named(type) != null;

    /// <summary>Whether the texts of a type can have a plus sign, and are otherwise digits, letters and the signs of a number or a date.</summary>
    public static bool IsPlain(Type type)
        => type == typeof(double) || type == typeof(float) || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type.FullName == "System.Half";

    /// <summary>
    /// The keys and values of a dictionary whose keys have a text: of the first dictionary interface the type is or
    /// has; null for any other type.
    /// </summary>
    public static (Type Key, Type Value)? Of(Type type)
    {
        foreach (Type candidate in type.GetInterfaces().Prepend(type))
        {
            if (candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() is Type definition
                && (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
                && Has(candidate.GenericTypeArguments[0]))
            {
                return (candidate.GenericTypeArguments[0], candidate.GenericTypeArguments[1]);
            }
        }

        return null;
    }

    /// <summary>The key a text is.</summary>
    /// <exception cref="FormatException">The text is of no such key.</exception>
    public static TKey Read<TKey>(string text)
    {
        try
        {
            return Reader<TKey>.Function(text);
        }
        catch (Exception error) when (error is FormatException or OverflowException or ArgumentException)
        {
            throw new KeyException($"The key '{text}' could not be read as {typeof(TKey).Name}: {error.Message}", error);
        }
    }

    /// <summary>The text of a key.</summary>
    public static string Text<TKey>(TKey key)
        => key switch
        {
            Enum value => EnumText(value),
            TimeSpan duration => duration.ToString("c", CultureInfo.InvariantCulture),
#if NETSTANDARD2_0
            double number => FloatingPointText.ToText(number),
            float number => FloatingPointText.ToText(number),
            IntPtr number => number.ToInt64().ToString(CultureInfo.InvariantCulture),
            UIntPtr number => number.ToUInt64().ToString(CultureInfo.InvariantCulture),
#else
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToTimeSpan().ToString("c", CultureInfo.InvariantCulture),
#endif
            DateTime date => date.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture),
            DateTimeOffset date => date.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
            IFormattable formattable when TextTypes.Of(typeof(TKey)) == null => Formatted(formattable, typeof(TKey)),
            _ => TextTypes.Text(key),
        };

    /// <summary>The name of an enum's value, those of flags with a comma between them, or its number where it has none.</summary>
    private static string EnumText(Enum value)
    {
        string text = value.ToString();

        // The number is written in the culture of the thread, whose sign need not be a hyphen; a name starts with a letter or an underscore.
        return text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_' || char.GetUnicodeCategory(text[0]) == UnicodeCategory.LetterNumber)
            ? text
            : ((IFormattable)Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture)).ToString(null, CultureInfo.InvariantCulture);
    }

    private static TKey ReadEnum<TKey>(string text)
    {
        // Two names can differ in case alone: the one that is written is the one meant.
        try
        {
            return (TKey)Enum.Parse(typeof(TKey), text, ignoreCase: false);
        }
        catch (ArgumentException)
        {
            return (TKey)Enum.Parse(typeof(TKey), text, ignoreCase: true);
        }
    }

    private static Delegate Make<TKey>(Func<string, TKey> read) => read;

    private static Dictionary<Type, Delegate> Known(params Delegate[] readers) => readers.ToDictionary(static read => read.Method.ReturnType);

#if NETSTANDARD2_0
    /// <summary>What reads one of the types that this build does not have and knows by its name, where the runtime has it; null for any other type.</summary>
    private static MethodInfo? Named(Type type)
        => type.Assembly != typeof(object).Assembly ? null
            : TextTypes.Of(type) != null ? TextTypes.Reader(type)
            : (TextTypes.IsDateOrTime(type) || TextTypes.IsNumber(type)) && TextParsers.IsParsable(type)
                ? typeof(TextParsers).GetMethod(nameof(TextParsers.Parse))!.MakeGenericMethod(type)
            : null;

    private static string Formatted(IFormattable key, Type type)
        => type.FullName switch
        {
            "System.DateOnly" => key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "System.TimeOnly" => key.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture).Replace(".0000000", string.Empty),
            _ => key.ToString(null, CultureInfo.InvariantCulture),
        };
#else
    private static MethodInfo? Named(Type type) => null;

    private static string Formatted(IFormattable key, Type type) => key.ToString(null, CultureInfo.InvariantCulture);
#endif

    /// <summary>What reads the keys of one type, found once.</summary>
    private static class Reader<TKey>
    {
        public static readonly Func<string, TKey> Function = Find();

        private static Func<string, TKey> Find()
            => typeof(TKey).IsEnum ? ReadEnum<TKey>
                : Readers.TryGetValue(typeof(TKey), out Delegate? known) ? (Func<string, TKey>)known
                : (Func<string, TKey>)Named(typeof(TKey))!.CreateDelegate(typeof(Func<string, TKey>));
    }
}

/// <summary>A key of a dictionary could not be read; the message says which.</summary>
internal sealed class KeyException(string message, Exception? inner = null) : FormatException(message, inner);
