using System.Linq.Expressions;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace IsomerAce;

/// <summary>
/// The conversions a compiled mapper applies when a source type differs from
/// the member it is assigned to. Each one is a static method from the source
/// type to the target type, so the mapper calls it without boxing.
/// </summary>
internal static class Conversions
{
    private static readonly HashSet<Type> ConvertTypes =
    [
        typeof(bool), typeof(char), typeof(sbyte), typeof(byte), typeof(short), typeof(ushort),
        typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal),
    ];

    private static readonly MethodInfo ParseMethod = Method(nameof(Parse));
    private static readonly MethodInfo ParseEnumMethod = Method(nameof(ParseEnum));
    private static readonly MethodInfo ToTextMethod = Method(nameof(ToText));
    private static readonly MethodInfo EnumNameMethod = Method(nameof(EnumName));

    private static readonly Dictionary<(Type From, Type To), MethodInfo> Fixed = new()
    {
        [(typeof(byte[]), typeof(Guid))] = Method(nameof(GuidFromBytes)),
#if !NETSTANDARD2_0
        [(typeof(DateTime), typeof(DateOnly))] = typeof(DateOnly).GetMethod(nameof(DateOnly.FromDateTime))!,
        [(typeof(DateTime), typeof(TimeOnly))] = typeof(TimeOnly).GetMethod(nameof(TimeOnly.FromDateTime))!,
        [(typeof(TimeSpan), typeof(TimeOnly))] = typeof(TimeOnly).GetMethod(nameof(TimeOnly.FromTimeSpan))!,
        [(typeof(DateOnly), typeof(DateTime))] = Method(nameof(DateTimeFromDateOnly)),
        [(typeof(TimeOnly), typeof(TimeSpan))] = Method(nameof(TimeSpanFromTimeOnly)),
#endif
        [(typeof(DateTime), typeof(DateTimeOffset))] = Method(nameof(DateTimeOffsetFromDateTime)),
        [(typeof(DateTimeOffset), typeof(DateTime))] = Method(nameof(DateTimeFromDateTimeOffset)),
        [(typeof(Guid), typeof(byte[]))] = Method(nameof(BytesFromGuid)),
    };

    private static readonly ConcurrentDictionary<(Type From, Type To), MethodInfo> Custom = new();

    /// <summary>Whether the caller has registered a conversion of their own for this pair.</summary>
    public static bool HasCustom(Type from, Type to) => Custom.ContainsKey((from, to));

    /// <summary>Registers a caller's conversion; it takes precedence over the built-in ones.</summary>
    public static void Add<TFrom, TTo>(Func<TFrom, TTo> convert)
    {
        CustomConversion<TFrom, TTo>.Function = convert;
        TextTypes.Note(typeof(TFrom), typeof(TTo));
        Custom[(typeof(TFrom), typeof(TTo))] = typeof(CustomConversion<TFrom, TTo>).GetMethod(nameof(CustomConversion<TFrom, TTo>.Convert))!;
    }

    /// <summary>
    /// Registers a caller's conversion that also takes the value the mapping call was made with;
    /// it takes precedence over the built-in ones.
    /// </summary>
    public static void Add<TFrom, TContext, TTo>(Func<TFrom, TContext, TTo> convert)
    {
        CustomConversion<TFrom, TContext, TTo>.Function = convert;
        TextTypes.Note(typeof(TFrom), typeof(TTo));
        Custom[(typeof(TFrom), typeof(TTo))] = typeof(CustomConversion<TFrom, TContext, TTo>).GetMethod(nameof(CustomConversion<TFrom, TContext, TTo>.Convert))!;
    }

    /// <summary>Whether a caller registered a conversion that produces <paramref name="type"/>.</summary>
    public static bool HasCustomTarget(Type type)
    {
        foreach ((Type From, Type To) key in Custom.Keys)
        {
            if (key.To == type)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The type a value of <paramref name="type"/> has on the evaluation stack:
    /// an enum is its underlying integer, anything else is itself.
    /// </summary>
    public static Type StackType(Type type) => type.IsEnum ? Enum.GetUnderlyingType(type) : type;

    /// <summary>
    /// A static method that takes a <paramref name="from"/> and returns the
    /// stack type of <paramref name="to"/> (not nullable), or null when there
    /// is none. Not for the case where the two already agree.
    /// </summary>
    public static MethodInfo? Find(Type from, Type to)
    {
        if (Custom.TryGetValue((from, to), out MethodInfo? custom))
        {
            return custom;
        }

        if (to.IsEnum)
        {
            return from == typeof(string)
                ? ParseEnumMethod.MakeGenericMethod(to)
                : Find(from, Enum.GetUnderlyingType(to));
        }

        if (from.IsEnum)
        {
            return to == typeof(string)
                ? EnumNameMethod.MakeGenericMethod(from)
                : Find(Enum.GetUnderlyingType(from), to);
        }

        if (ConvertTypes.Contains(from) && ConvertTypes.Contains(to))
        {
            return typeof(Convert).GetMethod("To" + to.Name, [from]);
        }

        if (Fixed.TryGetValue((from, to), out MethodInfo? method))
        {
            return method;
        }

        if (from == typeof(string) && TextTypes.Reader(to) is { } reader)
        {
            return reader;
        }

        if (from == typeof(string) && IsParsable(to))
        {
            return ParseMethod.MakeGenericMethod(to);
        }

        if (to == typeof(string) && from.IsValueType)
        {
            return ToTextMethod.MakeGenericMethod(from);
        }

        return null;
    }

    /// <summary>
    /// Converts a boxed value whose type is only known at run time. The slow
    /// path: compiled mappers use it for sources that do not say what they hold.
    /// </summary>
    public static TTarget Unbox<TTarget>(object value)
        => value is TTarget typed ? typed
            : RuntimeMaps<TTarget>.For(value.GetType()) is { } map ? map(value)
            : (TTarget)Change(value, typeof(TTarget));

    /// <summary>As <see cref="Unbox"/>, for a value with the name of what a constructor of the type takes on its own.</summary>
    public static TTarget UnboxNamed<TTarget>(object value)
    {
        Type type = Nullable.GetUnderlyingType(typeof(TTarget)) ?? typeof(TTarget);
        Type from = value.GetType();

        if (value is TTarget || HasCustom(from, type))
        {
            return Unbox<TTarget>(value);
        }

        if (from == typeof(string))
        {
            return TextTypes.NumberReader(type) is { } reader ? (TTarget)Invoke(() => reader.Invoke(null, [value])!) : Unbox<TTarget>(value);
        }

        return type.GetConstructor([from]) is { } constructor ? (TTarget)Invoke(() => constructor.Invoke([value])) : Unbox<TTarget>(value);
    }

    /// <summary>
    /// Whether <see cref="Unbox"/> has a conversion for the class of <paramref name="value"/>. One that has can fail for the
    /// value all the same.
    /// </summary>
    public static bool Fits<TTarget>(object value)
    {
        Type type = Nullable.GetUnderlyingType(typeof(TTarget)) ?? typeof(TTarget);
        Type from = value.GetType();

        return value is TTarget
            || (type.IsEnum && from == Enum.GetUnderlyingType(type))
            || RuntimeMaps<TTarget>.For(from) != null
            || Find(from, type) != null
            || (value is IConvertible && !from.IsEnum && from.Assembly != typeof(object).Assembly && Type.GetTypeCode(type) != TypeCode.Object);
    }

    /// <summary>What a call by reflection gives, with the exception it throws as it was thrown.</summary>
    private static object Invoke(Func<object> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    /// <summary>
    /// For a target that is a collection or an object: the mapping from each
    /// class of value met so far, where the engine has one. An array a
    /// provider only reports as <see cref="Array"/> becoming a list; a
    /// dictionary found inside another becoming an object.
    /// </summary>
    private static class RuntimeMaps<TTarget>
    {
        // An array counts as a single value where rows are read, but is a collection to convert here.
        private static readonly bool Applies = !TargetBinding.IsScalar(typeof(TTarget))
            || (typeof(TTarget).IsArray && typeof(TTarget) != typeof(byte[]));
        private static readonly ConcurrentDictionary<Type, Func<object, TTarget>?> Known = new();

        public static Func<object, TTarget>? For(Type valueType) => Applies ? Known.GetOrAdd(valueType, Create) : null;

        private static Func<object, TTarget>? Create(Type valueType)
        {
            ValueConversion conversion = ValueConversion.Find(valueType, typeof(TTarget));

            if (conversion.Kind is not (ConversionKind.Collection or ConversionKind.ObjectPair))
            {
                return null;
            }

            ParameterExpression value = Expression.Parameter(typeof(object));
            Type parameter = conversion.Method!.GetParameters()[0].ParameterType;

            return Expression.Lambda<Func<object, TTarget>>(
                Expression.Convert(Expression.Call(conversion.Method, Expression.Convert(value, parameter)), typeof(TTarget)),
                value).Compile();
        }
    }

    private static object Change(object value, Type targetType)
    {
        Type type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        Type from = value.GetType();

        if (type.IsEnum && from == Enum.GetUnderlyingType(type))
        {
            return Enum.ToObject(type, value);
        }

        if (Find(from, type) is MethodInfo conversion)
        {
            object converted = Invoke(() => conversion.Invoke(null, [value])!);
            return type.IsEnum ? Enum.ToObject(type, converted) : converted;
        }

        // An array that is no sequence says so where a sequence is wanted, as it does for a member that is declared as one.
        if (CollectionMaps.ElementType(type) != null && Routes.NoSequence(from) is { } refusal)
        {
            throw refusal;
        }

        if (from == typeof(string) && TextTypes.LacksReader(type))
        {
            throw new InvalidCastException(TextTypes.Advice(type));
        }

        return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Text as a <typeparamref name="T"/>, in the invariant culture. A date
    /// keeps what its text says about the zone: one that ends in Z is UTC and
    /// one that says nothing has no kind, where the default would turn the
    /// first into local time. A <see cref="DateTimeOffset"/> without an
    /// offset is taken as UTC, so that text means the same on every machine.
    /// </summary>
    public static T Parse<T>(string text)
#if !NETSTANDARD2_0
        where T : IParsable<T>
#endif
    {
        if (typeof(T) == typeof(DateTime))
        {
#if NETSTANDARD2_0
            DateTime date = Utf8Text.ParseDateTime(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
#else
            DateTime date = DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
#endif
            return Unsafe.As<DateTime, T>(ref date);
        }

        if (typeof(T) == typeof(DateTimeOffset))
        {
#if NETSTANDARD2_0
            DateTimeOffset date = Utf8Text.ParseDateTimeOffset(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
#else
            DateTimeOffset date = DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
#endif
            return Unsafe.As<DateTimeOffset, T>(ref date);
        }

#if NETSTANDARD2_0
        return TextParsers.Parse<T>(text);
#else
        return T.Parse(text, CultureInfo.InvariantCulture);
#endif
    }

    public static TEnum ParseEnum<TEnum>(string name) where TEnum : struct, Enum
        => Enum.Parse<TEnum>(name, ignoreCase: true);

    /// <summary>The name of an enum's value: the names of flags with a comma between them, the number of a value without a name.</summary>
    public static string EnumName<TEnum>(TEnum value) where TEnum : struct, Enum => EnumNames<TEnum>.Of(value);

    /// <summary>The names of an enum's values that have been asked for: the framework makes an object, and often the text, each time.</summary>
    private static class EnumNames<TEnum> where TEnum : struct, Enum
    {
        /// <summary>The most names that are kept: numbers without a name, and flags, can be as many as the data has.</summary>
        private const int MaxNames = 1024;

        private static readonly ConcurrentDictionary<TEnum, string> Known = new();
        private static int s_count;

        public static string Of(TEnum value)
        {
            if (Known.TryGetValue(value, out string? name))
            {
                return name;
            }

            name = value.ToString();

            // The framework writes the number of a value without a name in the culture of the thread, and what is kept is for every thread.
            if (Convert.ChangeType(value, typeof(TEnum).GetEnumUnderlyingType(), CultureInfo.InvariantCulture) is IFormattable number
                && name == number.ToString(null, CultureInfo.CurrentCulture))
            {
                name = number.ToString(null, CultureInfo.InvariantCulture);
            }

            // Threads that add at the same time can go past the limit by as many as they are.
            if (Volatile.Read(ref s_count) < MaxNames && Known.TryAdd(value, name))
            {
                Interlocked.Increment(ref s_count);
            }

            return name;
        }
    }

    /// <summary>
    /// A value as text, in the invariant culture. Dates and times are written
    /// as ISO 8601: the invariant culture's own form is month/day/year, which
    /// sorts wrongly and which a reader cannot tell from day/month/year. The
    /// fraction is written as far as it is not zero; a DateTime keeps its
    /// kind (nothing, Z or an offset).
    /// </summary>
    public static string ToText<T>(T value) where T : struct
    {
        // One of these tests is true for a given T and the rest are compiled away with it.
        if (typeof(T) == typeof(DateTime))
        {
            return Unsafe.As<T, DateTime>(ref value).ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture);
        }

        if (typeof(T) == typeof(DateTimeOffset))
        {
            return Unsafe.As<T, DateTimeOffset>(ref value).ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture);
        }

#if NETSTANDARD2_0
        // This runtime writes 15 digits (float: 7), which does not read back as the same number.
        if (typeof(T) == typeof(double))
        {
            return FloatingPointText.ToText(Unsafe.As<T, double>(ref value));
        }

        if (typeof(T) == typeof(float))
        {
            return FloatingPointText.ToText(Unsafe.As<T, float>(ref value));
        }
#else
        if (typeof(T) == typeof(DateOnly))
        {
            return Unsafe.As<T, DateOnly>(ref value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (typeof(T) == typeof(TimeOnly))
        {
            return Unsafe.As<T, TimeOnly>(ref value).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
        }
#endif

        return value is IFormattable formattable
            ? formattable.ToString(TextFormat<T>.Value, CultureInfo.InvariantCulture)
            : value.ToString()!;
    }

    /// <summary>The format a type that has no case of its own in <see cref="ToText"/> is written in; null for the type's default.</summary>
    internal static class TextFormat<T>
    {
#if NETSTANDARD2_0
        // This build has no DateOnly and TimeOnly, but the runtime it is loaded in can have them: they are known by name.
        public static readonly string? Value = typeof(T).FullName switch
        {
            "System.DateOnly" => Taken("yyyy-MM-dd"),
            "System.TimeOnly" => Taken("HH:mm:ss.FFFFFFF"),
            _ => null,
        };

        /// <summary>The format, or null where the type does not take it: one of the caller's own can have the name.</summary>
        private static string? Taken(string format)
        {
            try
            {
                return default(T) is IFormattable value && value.ToString(format, CultureInfo.InvariantCulture) is not null ? format : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
#else
        public static readonly string? Value = null;
#endif
    }

    public static Guid GuidFromBytes(byte[] bytes) => new(bytes);

#if !NETSTANDARD2_0
    public static DateTime DateTimeFromDateOnly(DateOnly date) => date.ToDateTime(TimeOnly.MinValue);

    public static TimeSpan TimeSpanFromTimeOnly(TimeOnly time) => time.ToTimeSpan();
#endif

    /// <summary>As .NET converts: UTC stays UTC, anything else is taken as local time.</summary>
    public static DateTimeOffset DateTimeOffsetFromDateTime(DateTime dateTime) => new(dateTime);

    /// <summary>The same moment, as UTC: the one DateTime that does not depend on the machine's zone.</summary>
    public static DateTime DateTimeFromDateTimeOffset(DateTimeOffset date) => date.UtcDateTime;

    public static byte[] BytesFromGuid(Guid value) => value.ToByteArray();

    private static bool IsParsable(Type type)
    {
#if NETSTANDARD2_0
        return TextParsers.IsParsable(type);
#else
        foreach (Type implemented in type.GetInterfaces())
        {
            if (implemented.IsGenericType
                && implemented.GetGenericTypeDefinition() == typeof(IParsable<>)
                && implemented.GenericTypeArguments[0] == type)
            {
                return true;
            }
        }

        return false;
#endif
    }

    private static MethodInfo Method(string name) => typeof(Conversions).GetMethod(name)!;
}

/// <summary>Holds one registered conversion where compiled code can call it as a static method.</summary>
internal static class CustomConversion<TFrom, TTo>
{
    public static Func<TFrom, TTo>? Function;

    public static TTo Convert(TFrom value) => Function!(value);
}

/// <summary>Holds one registered conversion that takes the value of the call where compiled code can call it as a static method.</summary>
internal static class CustomConversion<TFrom, TContext, TTo>
{
    public static Func<TFrom, TContext, TTo>? Function;

    public static TTo Convert(TFrom value) => Function!(value, CallValue.ForConversion<TContext>(typeof(TFrom), typeof(TTo)));
}
