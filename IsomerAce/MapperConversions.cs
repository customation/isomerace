namespace IsomerAce;

/// <summary>
/// Conversions of your own, for types the library does not know how to fill.
/// </summary>
public static class MapperConversions
{
    /// <summary>
    /// Registers how a <typeparamref name="TFrom"/> becomes a <typeparamref name="TTo"/>,
    /// whatever the source: a member of an object, a value of a dictionary, a
    /// column of a result (where <typeparamref name="TFrom"/> is the type the
    /// provider reports for the column). It takes precedence over a built-in
    /// conversion of the same pair, and makes <typeparamref name="TTo"/> a
    /// single value that can be read from one source value.
    /// </summary>
    /// <remarks>
    /// Register at start-up. A mapper compiled before the registration keeps
    /// what it was compiled with.
    /// </remarks>
    public static void Add<TFrom, TTo>(Func<TFrom, TTo> convert) => Conversions.Add(convert);

    /// <summary>
    /// As <see cref="Add{TFrom, TTo}"/>, for a conversion that needs more than the
    /// value: it also gets what the mapping call was made with
    /// (<see cref="Mapper{TSource, TTarget}.With"/>), wherever the conversion is
    /// reached from it. A call with no value, or one that is not a
    /// <typeparamref name="TContext"/> (the class itself, a class derived from it,
    /// or an interface it implements), is an error when the conversion is called.
    /// A pair of types has one conversion: this replaces one added without a value, and the other way round.
    /// Only mapping calls made with <c>With</c> have a value: writing through a target, bulk insert and a query have none, and fail on a conversion that asks for one.
    /// </summary>
    /// <remarks>Register at start-up. A mapper compiled before the registration keeps what it was compiled with.</remarks>
    public static void Add<TFrom, TContext, TTo>(Func<TFrom, TContext, TTo> convert) => Conversions.Add(convert);
}
