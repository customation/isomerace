using System.Linq.Expressions;
using System.Net;
using System.Reflection;
using System.Text;

namespace IsomerAce;

/// <summary>Marks what a target answers an open put with that is asked after those of a class derived from the target.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class AskedLastAttribute : Attribute;

/// <summary>
/// The types of the framework that are their text, although they have properties: a <see cref="Uri"/>, a
/// <see cref="Version"/>, an <see cref="IPAddress"/> and a <c>Rune</c>, and what derives from one. One list for
/// what writes such a value as text and for what reads text into one. A class derived from one of them is read by its
/// own static <c>Parse</c>, else by its constructor that takes the text; one with a public parameterless constructor
/// is also an object like any other, whose members are set. A build for a framework without the
/// <c>Rune</c> knows the one of the runtime it is loaded in by its name.
/// </summary>
/// <remarks>
/// It uses the framework alone, so that the JSON code can have it too, and is told of the caller's conversions. Any other type that formats itself and
/// is read from text by itself is found by what it implements; see <see cref="Conversions"/>.
/// </remarks>
internal static class TextTypes
{
#if NETSTANDARD2_0
    private const string RuneName = "System.Text.Rune";
#endif

    /// <summary>The conversions of the caller's own from or to a type that has a text here.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type From, Type To), bool> Converted = new();

    /// <summary>
    /// Takes note of a conversion a caller registers, for the code that uses the framework alone: what the
    /// caller says about a type comes before its text.
    /// </summary>
    public static void Note(Type from, Type to) => Converted[(from, to)] = true;

    /// <summary>Whether a caller registered a conversion from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static bool IsConverted(Type from, Type to) => Converted.ContainsKey((from, to));

    /// <summary>Whether a caller registered a conversion from <paramref name="from"/> to one of <paramref name="targets"/>.</summary>
    public static bool IsConvertedTo(Type from, HashSet<Type> targets)
    {
        foreach ((Type From, Type To) pair in Converted.Keys)
        {
            if (pair.From == from && targets.Contains(pair.To))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a type is never put together from values of its own: one of the types that are their text
    /// (<see cref="IsRead"/>), or a number that is no primitive, whose properties do not say what number it is.
    /// </summary>
    public static bool IsKnown(Type type) => IsNumber(type) || IsRead(type);

    /// <summary>
    /// Whether a type is made from its text where it is read: one of the types, or a class derived from one that is
    /// made from text and has no public parameterless constructor. Any other derived class is an object with members.
    /// </summary>
    public static bool IsRead(Type type)
        => Base(type) is { } known && (known == type || (type.GetConstructor(Type.EmptyTypes) == null && Reader(type) != null));

    /// <summary>
    /// Whether a value of <paramref name="type"/> is written as one value and never as an object of its members: a type
    /// that is its text (<see cref="Of"/>) or a number, a culture, or a part of a program (a <see cref="System.Type"/>, a member, an assembly,
    /// a delegate), whose properties lead back to it.
    /// </summary>
    public static bool IsWhole(Type type)
        => IsNumber(type)
            || Of(type) != null
            || typeof(System.Globalization.CultureInfo).IsAssignableFrom(type)
            || typeof(MemberInfo).IsAssignableFrom(type)
            || typeof(Assembly).IsAssignableFrom(type)
            || typeof(Module).IsAssignableFrom(type)
            || typeof(Delegate).IsAssignableFrom(type);

#if NETSTANDARD2_0
    /// <summary>Whether a type is a number of the framework that is no primitive: one this build does not have is known by its name.</summary>
    public static bool IsNumber(Type type)
        => type == typeof(System.Numerics.BigInteger)
            || (type.IsValueType && type.FullName is "System.Half" or "System.Int128" or "System.UInt128");

    /// <summary>Whether a type is the date or the time of day of the runtime, which this build does not have and knows by its name.</summary>
    public static bool IsDateOrTime(Type type) => type.IsValueType && type.FullName is "System.DateOnly" or "System.TimeOnly";

    /// <summary>
    /// Whether a type is one value that can also be made from its parts, and written as them, where nothing takes the
    /// value itself: a date as Year, Month and Day.
    /// </summary>
    public static bool HasParts(Type type) => IsDateOrTime(type);
#else
    /// <summary>Whether a type is one value that can also be made from its parts, which none is in this build: it has a date and a time of day of its own.</summary>
    public static bool HasParts(Type type) => false;

    /// <summary>Whether a type is a number of the framework that is no primitive.</summary>
    public static bool IsNumber(Type type)
        => type == typeof(System.Numerics.BigInteger) || type == typeof(Half) || type == typeof(Int128) || type == typeof(UInt128);
#endif

    /// <summary>
    /// The type of the list a value of <paramref name="type"/> is written as: the type itself, or the one it derives from; null for
    /// none. A class derived from <see cref="Uri"/> with a public parameterless constructor is written as the object it is read as.
    /// </summary>
    public static Type? Of(Type type)
        => Base(type) is { } known && !(known == typeof(Uri) && known != type && type.GetConstructor(Type.EmptyTypes) != null) ? known : null;

    /// <summary>The type of the list that <paramref name="type"/> is or derives from; null for none.</summary>
    public static Type? Base(Type type)
        => typeof(Uri).IsAssignableFrom(type) ? typeof(Uri)
            : typeof(Version).IsAssignableFrom(type) ? typeof(Version)
            : typeof(IPAddress).IsAssignableFrom(type) ? typeof(IPAddress)
            : IsRune(type) ? type
            : null;

    /// <summary>The text of a value of one of the types: that of a <see cref="Uri"/> is the text it was made from.</summary>
    public static string Text<T>(T value) => value is Uri uri ? uri.OriginalString : value!.ToString()!;

    /// <summary>The static method that reads text into <paramref name="type"/>, which is one of the types; null for any other.</summary>
    public static MethodInfo? Reader(Type type)
        => type == typeof(Uri) ? Method(nameof(ReadUri))
            : type == typeof(Version) ? Method(nameof(ReadVersion))
            : type == typeof(IPAddress) ? Method(nameof(ReadAddress))
            : IsRune(type) ? RuneReader(type)
            : Base(type) != null && (Parser(type) ?? (MethodBase?)Constructor(type)) != null ? Method(nameof(ReadDerived)).MakeGenericMethod(type)
            : null;

    /// <summary>Whether a type is a class derived from one of the types, of the caller's or the framework's.</summary>
    public static bool IsDerived(Type type) => Base(type) is { } known && known != type;

    /// <summary>Whether a type is a class derived from one of the types that is not made from its text by itself.</summary>
    public static bool LacksReader(Type type) => IsDerived(type) && Reader(type) == null;

    /// <summary>What to do about a class derived from one of the types that is not made from its text by itself.</summary>
    public static string Advice(Type type)
        => $"{type.Name} has no public constructor that takes its text: register a conversion with Mapper.AddConversion<string, {type.Name}>.";

    /// <summary>A class derived from one of the types, by its own Parse or its constructor that takes the text.</summary>
    public static T ReadDerived<T>(string text) => Derived<T>.Make(text);

    /// <summary>The class's own static <c>Parse</c>, with a format provider or without one; null for none.</summary>
    private static MethodInfo? Parser(Type type)
        => Array.Find([type.GetMethod("Parse", OfTheClass, null, [typeof(string), typeof(IFormatProvider)], null), type.GetMethod("Parse", OfTheClass, null, [typeof(string)], null)],
            method => method?.ReturnType == type);

    private const BindingFlags OfTheClass = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>The public constructor whose first parameter is the text and whose others can be left out, the one with the fewest; null for none.</summary>
    private static ConstructorInfo? Constructor(Type type)
        => type.IsAbstract
            ? null
            : type.GetConstructors()
                .Where(constructor => constructor.GetParameters() is [{ } text, ..] parameters
                    && text.ParameterType == typeof(string) && parameters.Skip(1).All(parameter => parameter.HasDefaultValue))
                .OrderBy(constructor => constructor.GetParameters().Length)
                .FirstOrDefault();

    /// <summary>What makes a derived class of its text, compiled once.</summary>
    private static class Derived<T>
    {
        public static readonly Func<string, T> Make = Create();

        private static Func<string, T> Create()
        {
            ParameterExpression text = Expression.Parameter(typeof(string));
            MethodInfo? parse = Parser(typeof(T));
            ConstructorInfo? constructor = parse == null ? Constructor(typeof(T)) : null;

            Expression[] arguments = [.. (parse ?? (MethodBase)constructor!).GetParameters().Select((parameter, index)
                => index == 0 ? text
                    : parse != null ? Expression.Constant(System.Globalization.CultureInfo.InvariantCulture, typeof(IFormatProvider))
                    : parameter.DefaultValue == null ? Expression.Default(parameter.ParameterType)
                    : (Expression)Expression.Convert(Expression.Constant(parameter.DefaultValue), parameter.ParameterType))];

            return Expression.Lambda<Func<string, T>>(
                parse != null ? Expression.Call(parse, arguments) : Expression.New(constructor!, arguments), text).Compile();
        }
    }

    /// <summary>An absolute or a relative address, which keeps the text.</summary>
    public static Uri ReadUri(string text) => new(text, UriKind.RelativeOrAbsolute);

    /// <summary>
    /// The static method that reads text into <paramref name="type"/> where the name of the value says that it is the number a
    /// constructor takes: an address as 16777343, a scalar value as 65. Null for a type without one.
    /// </summary>
    public static MethodInfo? NumberReader(Type type)
        => type == typeof(IPAddress) ? Method(nameof(ReadNumberedAddress))
            : IsRune(type) && RuneReader(type) != null ? NumberedRuneReader(type)
            : null;

    /// <summary>An address of its number, or of its text where that is no number of one.</summary>
    public static IPAddress ReadNumberedAddress(string text)
        => long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long number) && number is >= 0 and <= uint.MaxValue
            ? new IPAddress(number)
            : ReadAddress(text);

    /// <summary>The number of a scalar value in its text; one character is the value itself, a digit too.</summary>
    private static int? RuneNumber(string text)
        => text.Length > 1 && int.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number) ? number : null;

    public static Version ReadVersion(string text) => Version.Parse(text);

    public static IPAddress ReadAddress(string text) => IPAddress.Parse(text);

    private static MethodInfo Method(string name) => typeof(TextTypes).GetMethod(name)!;

    private static FormatException NotOneRune(string text) => new($"'{text}' is not one Unicode scalar value.");

#if NETSTANDARD2_0
    private static bool IsRune(Type type) => type.FullName == RuneName;

    /// <summary>The reader of the runtime's own type; null where a type of that name is not made from a number.</summary>
    private static MethodInfo? RuneReader(Type type)
        => type.IsValueType && type.GetConstructor([typeof(int)]) != null
            ? Method(nameof(ReadRune)).MakeGenericMethod(type)
            : null;

    private static MethodInfo NumberedRuneReader(Type type) => Method(nameof(ReadNumberedRune)).MakeGenericMethod(type);

    /// <summary>The scalar value with the number the text is, else the one the text is.</summary>
    public static TRune ReadNumberedRune<TRune>(string text) => RuneNumber(text) is { } number ? Runes<TRune>.Make(number) : ReadRune<TRune>(text);

    /// <summary>The one scalar value the text is.</summary>
    public static TRune ReadRune<TRune>(string text) => Runes<TRune>.Make(text.Length switch
    {
        1 when !char.IsSurrogate(text[0]) => text[0],
        2 when char.IsSurrogatePair(text[0], text[1]) => char.ConvertToUtf32(text[0], text[1]),
        _ => throw NotOneRune(text),
    });

    /// <summary>The constructor of the runtime's type, compiled once.</summary>
    private static class Runes<TRune>
    {
        public static readonly Func<int, TRune> Make = Create();

        private static Func<int, TRune> Create()
        {
            ParameterExpression value = Expression.Parameter(typeof(int));

            return Expression.Lambda<Func<int, TRune>>(Expression.New(typeof(TRune).GetConstructor([typeof(int)])!, value), value).Compile();
        }
    }
#else
    private static bool IsRune(Type type) => type == typeof(Rune);

    private static MethodInfo RuneReader(Type type) => Method(nameof(ReadRune));

    private static MethodInfo NumberedRuneReader(Type type) => Method(nameof(ReadNumberedRune));

    /// <summary>The scalar value with the number the text is, else the one the text is.</summary>
    public static Rune ReadNumberedRune(string text) => RuneNumber(text) is { } number ? new Rune(number) : ReadRune(text);

    /// <summary>The one scalar value the text is.</summary>
    public static Rune ReadRune(string text)
        => Rune.DecodeFromUtf16(text, out Rune rune, out int length) == System.Buffers.OperationStatus.Done && length == text.Length
            ? rune
            : throw NotOneRune(text);
#endif
}
