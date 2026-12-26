#if NETSTANDARD2_0
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;

namespace IsomerAce;

/// <summary>
/// Text to a value for a type's own static Parse method. Newer runtimes mark
/// such types with IParsable and call the method through the interface; this
/// runtime has no such interface, so the method is found by reflection, once
/// for each type, and called through a delegate.
/// </summary>
internal static class TextParsers
{
    // These parse with a Parse(string) that takes no format provider.
    private static readonly Type[] PlainParse = [typeof(bool), typeof(char), typeof(Guid)];

    private static readonly ConcurrentDictionary<Type, MethodInfo?> Methods = new();

    /// <summary>Whether text can become a <paramref name="type"/> by its own Parse method.</summary>
    public static bool IsParsable(Type type) => type == typeof(IntPtr) || type == typeof(UIntPtr) || Methods.GetOrAdd(type, Find) != null;

    /// <summary>Text as a <typeparamref name="T"/>, in the invariant culture.</summary>
    public static T Parse<T>(string text) => TypeParser<T>.Function(text);

    private static MethodInfo? Find(Type type)
    {
        MethodInfo? method = type.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, null,
            [typeof(string), typeof(IFormatProvider)], null);

        if (method == null && Array.IndexOf(PlainParse, type) >= 0)
        {
            method = type.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, null, [typeof(string)], null);
        }

        return method != null && method.ReturnType == type ? method : null;
    }

    private static class TypeParser<T>
    {
        public static readonly Func<string, T> Function = Create();

        private static Func<string, T> Create()
        {
            // The same numbers as newer runtimes give, to the last bit.
            const NumberStyles Style = NumberStyles.Float | NumberStyles.AllowThousands;
            if (typeof(T) == typeof(double))
            {
                return (Func<string, T>)(object)new Func<string, double>(text => FloatingPointParsing.Parse(text, Style));
            }

            if (typeof(T) == typeof(float))
            {
                return (Func<string, T>)(object)new Func<string, float>(text => FloatingPointParsing.ParseSingle(text, Style));
            }

            // The parsers of the pointer-sized integers came with later runtimes.
            if (typeof(T) == typeof(IntPtr))
            {
                return (Func<string, T>)(object)new Func<string, IntPtr>(text => new IntPtr(long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)));
            }

            if (typeof(T) == typeof(UIntPtr))
            {
                return (Func<string, T>)(object)new Func<string, UIntPtr>(text => new UIntPtr(ulong.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture)));
            }

            MethodInfo method = Methods.GetOrAdd(typeof(T), Find)
                ?? throw new InvalidOperationException($"{typeof(T)} has no Parse method.");

            if (method.GetParameters().Length == 1)
            {
                return (Func<string, T>)method.CreateDelegate(typeof(Func<string, T>));
            }

            Func<string, IFormatProvider, T> parse = (Func<string, IFormatProvider, T>)method.CreateDelegate(typeof(Func<string, IFormatProvider, T>));
            return text => parse(text, CultureInfo.InvariantCulture);
        }
    }
}
#endif
