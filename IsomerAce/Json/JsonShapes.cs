using System.Reflection;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// Reads of the types <see cref="JsonSource"/> is asked for by shape, not by
/// name: every enum, the number types that have no conversion of their own, and the types that are their text.
/// </summary>
internal static class JsonShapes
{
    private static readonly MethodInfo EnumerationMethod = typeof(JsonReads).GetMethod(nameof(JsonReads.Enumeration))!;

    /// <summary>
    /// The number types that are no primitive to the engine, or have no text
    /// conversion on every runtime: left alone, a struct such as a half or a
    /// 128-bit integer would be read as an object that has no values.
    /// </summary>
    private static readonly Dictionary<Type, Delegate> Numbers = new()
    {
        [typeof(IntPtr)] = new Func<JsonElement, IntPtr>(JsonReads.Pointer),
        [typeof(UIntPtr)] = new Func<JsonElement, UIntPtr>(JsonReads.UnsignedPointer),
        [typeof(System.Numerics.BigInteger)] = new Func<JsonElement, System.Numerics.BigInteger>(JsonReads.Big),
#if NET
        [typeof(Half)] = new Func<JsonElement, Half>(JsonReads.Half),
        [typeof(Int128)] = new Func<JsonElement, Int128>(JsonReads.Wide),
        [typeof(UInt128)] = new Func<JsonElement, UInt128>(JsonReads.UnsignedWide),
#endif
    };

    /// <summary>
    /// The read of <paramref name="wanted"/> from an element, or null when the source does not read it by shape:
    /// an enum, one of the number types, or a type that is its text.
    /// </summary>
    /// <param name="wanted">The type a member wants.</param>
    public static Delegate? For(Type wanted)
    {
        if (Numbers.TryGetValue(wanted, out Delegate? number))
        {
            return number;
        }

        return wanted.IsEnum ? EnumerationMethod.MakeGenericMethod(wanted).CreateDelegate(Function(wanted)) : JsonTexts.Conversion(wanted);
    }

    private static Type Function(Type result) => typeof(Func<,>).MakeGenericType(typeof(JsonElement), result);
}
