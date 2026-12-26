#if !NET
using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The date, the time of day and the numbers that this build does not have and the runtime it is loaded in can
/// have, known by their names (<see cref="TextTypes"/>): written and read as the build for that runtime does.
/// </summary>
internal static class JsonRuntimeTypes
{
    private static readonly string[] DateFormats = ["yyyy-MM-dd"];

    private static readonly string[] TimeFormats =
    [
        "H:m", "H:m:s", "H:m:s.f", "H:m:s.ff", "H:m:s.fff", "H:m:s.ffff", "H:m:s.fffff", "H:m:s.ffffff", "H:m:s.fffffff",
    ];

    /// <summary>What writes a value of <typeparamref name="T"/> without a name; null for a type that is none of these.</summary>
    public static Action<Utf8JsonWriter, T>? Writer<T>()
        => !IsOne(typeof(T)) ? null
            : typeof(T).Name switch
            {
                "DateOnly" => static (writer, value) => writer.WriteStringValue(Formatted(value, "yyyy-MM-dd")),
                "TimeOnly" => static (writer, value) => writer.WriteStringValue(Time(Formatted(value, "HH:mm:ss.fffffff"))),
                _ => WriteNumber,
            };

    /// <summary>What makes a value of <typeparamref name="T"/> of a JSON string; null for a type that is not read from one.</summary>
    public static Func<string, T>? FromText<T>()
    {
        if (!IsOne(typeof(T)) || !TextTypes.IsDateOrTime(typeof(T)))
        {
            return null;
        }

        string[] formats = typeof(T).Name == "TimeOnly" ? TimeFormats : DateFormats;
        Func<DateTime, T> make = Maker<T>();

        return text => DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.NoCurrentDateDefault, out DateTime read)
            ? make(read)
            : throw new FormatException($"String '{text}' was not recognized as a valid {typeof(T).Name}.");
    }

    /// <summary>
    /// What makes a date of an object with a Year, a Month and a Day, and a time of day of one with its Ticks, else its Hour,
    /// Minute, Second, Millisecond and Microsecond, of which those that are not there are 0. The names are in any case.
    /// </summary>
    public static Func<JsonElement, T> FromParts<T>()
    {
        Func<DateTime, T> make = Maker<T>();

        if (typeof(T).Name == "DateOnly")
        {
            return element => make(new DateTime(
                (int)(Part(element, "Year") ?? throw Lacks(typeof(T), "Year")),
                (int)(Part(element, "Month") ?? throw Lacks(typeof(T), "Month")),
                (int)(Part(element, "Day") ?? throw Lacks(typeof(T), "Day"))));
        }

        return element => make(new DateTime(Part(element, "Ticks") ?? (
            (Part(element, "Hour") ?? throw Lacks(typeof(T), "Hour")) * TimeSpan.TicksPerHour
            + (Part(element, "Minute") ?? 0) * TimeSpan.TicksPerMinute
            + (Part(element, "Second") ?? 0) * TimeSpan.TicksPerSecond
            + (Part(element, "Millisecond") ?? 0) * TimeSpan.TicksPerMillisecond
            + (Part(element, "Microsecond") ?? 0) * (TimeSpan.TicksPerMillisecond / 1000))));
    }

    private static long? Part(JsonElement element, string name)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind != JsonValueKind.Null)
            {
                return property.Value.GetInt64();
            }
        }

        return null;
    }

    private static FormatException Lacks(Type type, string part) => new($"A {type.Name} is read from a JSON string, or from an object with its parts, and this one has no {part}.");

    /// <summary>The constructor of the runtime's type, called with the date or the time of day of a <see cref="DateTime"/>.</summary>
    private static Func<DateTime, T> Maker<T>()
    {
        ParameterExpression date = Expression.Parameter(typeof(DateTime));
        bool time = typeof(T).Name == "TimeOnly";

        NewExpression made = time
            ? Expression.New(typeof(T).GetConstructor([typeof(long)])!, Expression.Property(Expression.Property(date, nameof(DateTime.TimeOfDay)), nameof(TimeSpan.Ticks)))
            : Expression.New(typeof(T).GetConstructor([typeof(int), typeof(int), typeof(int)])!,
                Expression.Property(date, nameof(DateTime.Year)), Expression.Property(date, nameof(DateTime.Month)), Expression.Property(date, nameof(DateTime.Day)));

        return Expression.Lambda<Func<DateTime, T>>(made, date).Compile();
    }

    /// <summary>What makes a value of <typeparamref name="T"/> of the digits of a JSON number; null for a type that is not read from one.</summary>
    public static Func<string, T>? FromDigits<T>()
        => IsOne(typeof(T)) && TextTypes.IsNumber(typeof(T)) ? Number<T>() : null;

    /// <summary>Whether <paramref name="type"/> is one of the types, with the members that the runtime's own has: a caller can have a type of that name.</summary>
    private static bool IsOne(Type type)
        => typeof(IFormattable).IsAssignableFrom(type) && type.IsValueType && type != typeof(BigInteger)
            && type.FullName switch
            {
                "System.DateOnly" => type.GetConstructor([typeof(int), typeof(int), typeof(int)]) != null,
                "System.TimeOnly" => type.GetConstructor([typeof(long)]) != null,
                "System.Half" => Operator(typeof(double), type) != null && Operator(type, typeof(double)) != null,
                "System.Int128" or "System.UInt128" => Parser(type) != null,
                _ => false,
            };

    private static Func<string, T> Number<T>()
    {
        if (typeof(T).Name == "Half")
        {
            Func<double, T> narrow = (Func<double, T>)Operator(typeof(double), typeof(T))!.CreateDelegate(typeof(Func<double, T>));
            Func<T, double> widen = (Func<T, double>)Operator(typeof(T), typeof(double))!.CreateDelegate(typeof(Func<T, double>));

            return digits =>
            {
                double number = FloatingPointParsing.Parse(digits, NumberStyles.Float);
                T half = narrow(number);

                return double.IsInfinity(widen(half)) && !double.IsInfinity(number)
                    ? throw new FormatException($"{digits} is out of the range of a Half.")
                    : half;
            };
        }

        Func<string, NumberStyles, IFormatProvider, T> parse
            = (Func<string, NumberStyles, IFormatProvider, T>)Parser(typeof(T))!.CreateDelegate(typeof(Func<string, NumberStyles, IFormatProvider, T>));

        // A zero can be written with a sign; no other negative number is an unsigned one.
        return typeof(T).Name == "UInt128"
            ? digits => parse(digits == "-0" ? "0" : digits, NumberStyles.None, CultureInfo.InvariantCulture)
            : digits => parse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    private static MethodInfo? Parser(Type type)
        => type.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, null, [typeof(string), typeof(NumberStyles), typeof(IFormatProvider)], null);

    private static MethodInfo? Operator(Type from, Type to)
        => Array.Find((from == typeof(double) ? to : from).GetMethods(BindingFlags.Public | BindingFlags.Static),
            method => method.Name is "op_Explicit" or "op_Implicit" && method.ReturnType == to && method.GetParameters()[0].ParameterType == from);

    private static string Formatted<T>(T value, string? format) => ((IFormattable)value!).ToString(format, CultureInfo.InvariantCulture);

    /// <summary>A time without the fraction where it is zero.</summary>
    private static string Time(string text) => text.EndsWith(".0000000", StringComparison.Ordinal) ? text[..8] : text;

    /// <summary>The digits of a number in the invariant culture. A half that is NaN or infinite fails as a double does.</summary>
    private static void WriteNumber<T>(Utf8JsonWriter writer, T value)
    {
        string digits = Formatted(value, null);

        if (!char.IsDigit(digits[digits.Length - 1]))
        {
            writer.WriteNumberValue(double.NaN);
            return;
        }

        writer.WriteRawValue(digits, skipInputValidation: true);
    }
}
#endif
