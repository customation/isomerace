using System.Reflection;

namespace IsomerAce;

/// <summary>How a value of one type becomes a value of another.</summary>
internal enum ConversionKind
{
    /// <summary>There is none.</summary>
    None,

    /// <summary>It is one already: the same type, a base class or interface, or object.</summary>
    Assignable,

    /// <summary>An enum and its number, or two enums over the same number: the same bits.</summary>
    SameBits,

    /// <summary>A static method does it: a built-in or registered conversion.</summary>
    Method,

    /// <summary>A collection, mapped element by element.</summary>
    Collection,

    /// <summary>A source with values of its own and an object, mapped member by member through their own pair.</summary>
    ObjectPair,

    /// <summary>Decided per value at run time, from the class the value turns out to have.</summary>
    Runtime,

    /// <summary>A collection that is one already, made into a new one with the same elements; a null stays null.</summary>
    Copy,
}

/// <summary>
/// The conversion between two types, neither of them nullable, for a value
/// that is not null. Every back end follows the same choice.
/// </summary>
/// <param name="Kind">How it is done.</param>
/// <param name="Method">
/// The static method to call, for <see cref="ConversionKind.Method"/>,
/// <see cref="ConversionKind.Collection"/>, <see cref="ConversionKind.ObjectPair"/>,
/// <see cref="ConversionKind.Runtime"/> and <see cref="ConversionKind.Copy"/>.
/// </param>
internal readonly record struct ValueConversion(ConversionKind Kind, MethodInfo? Method = null)
{
    private static readonly MethodInfo UnboxMethod = typeof(Conversions).GetMethod(nameof(Conversions.Unbox))!;

    /// <summary>
    /// The conversion from <paramref name="from"/> to <paramref name="to"/>.
    /// In order of preference: already assignable, the same bits, a
    /// conversion method, a collection pair, an object pair, and for a source
    /// typed as object a choice at run time.
    /// </summary>
    public static ValueConversion Find(Type from, Type to)
    {
        if (IsAssignable(from, to))
        {
            return new ValueConversion(ConversionKind.Assignable);
        }

        if (from.IsValueType && to.IsValueType && Conversions.StackType(from) == Conversions.StackType(to))
        {
            return new ValueConversion(ConversionKind.SameBits);
        }

        if (Conversions.Find(from, to) is MethodInfo conversion)
        {
            return new ValueConversion(ConversionKind.Method, conversion);
        }

        if (CollectionMaps.Find(from, to) is MethodInfo collection)
        {
            return new ValueConversion(ConversionKind.Collection, collection);
        }

        if (!MapSources.For(from).IsSingle(to))
        {
            return new ValueConversion(ConversionKind.ObjectPair,
                typeof(Mapper<,>).MakeGenericType(from, to).GetMethod("Map", BindingFlags.NonPublic | BindingFlags.Static, null, [from], null)!);
        }

        return from == typeof(object) ? AtRunTime(to) : default;
    }

    /// <summary>The conversion of a boxed value to <paramref name="to"/>, which may be nullable.</summary>
    public static ValueConversion AtRunTime(Type to)
        => new(ConversionKind.Runtime, UnboxMethod.MakeGenericMethod(to));

    /// <summary>
    /// The conversion of the one value a <paramref name="to"/> is made from, which may be nullable, where the value has the name of what a
    /// constructor of the type takes on its own: as that constructor has it, else as any other value. Null where the
    /// name says nothing, and where the type of the value has a conversion of its own.
    /// </summary>
    public static ValueConversion? Named(string name, Type from, Type to)
    {
        Type core = Nullable.GetUnderlyingType(to) ?? to;

        if (!TextTypes.IsKnown(core) || !core.GetConstructors().Any(constructor => constructor.GetParameters() is [{ } only]
            && string.Equals(only.Name, SourceBinding.Loose(name), StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return from == typeof(object) ? new(ConversionKind.Runtime, typeof(Conversions).GetMethod(nameof(Conversions.UnboxNamed))!.MakeGenericMethod(to))
            : from == typeof(string) && !Conversions.HasCustom(from, core) && TextTypes.NumberReader(core) is { } reader ? new(ConversionKind.Method, reader)
            : null;
    }

    /// <summary>
    /// Whether a <paramref name="from"/> is a <paramref name="to"/> already. A
    /// value type is never taken as its nullable form here, although
    /// <see cref="Type.IsAssignableFrom"/> says it is one.
    /// </summary>
    public static bool IsAssignable(Type from, Type to)
        => from == to || (!to.IsValueType && to.IsAssignableFrom(from));

    /// <summary>Whether a <paramref name="from"/> becomes one value of type <paramref name="to"/>: as it is, by a conversion, or as a value of any class is, when it is read.</summary>
    public static bool IsKnown(Type from, Type to)
        => from == typeof(object) || IsAssignable(from, to) || Conversions.Find(Nullable.GetUnderlyingType(from) ?? from, to) != null;

    /// <summary>Whether both are objects with members of their own.</summary>
    public static bool IsObjectPair(Type from, Type to)
        => SourceBinding.IsObject(from) ? SourceBinding.IsObject(to) || TextTypes.HasParts(to) : TextTypes.HasParts(from) && SourceBinding.IsObject(to);
}
