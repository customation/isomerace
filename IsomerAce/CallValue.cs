namespace IsomerAce;

/// <summary>
/// The value a mapping call was made with (<c>Mapper&lt;S, T&gt;.With(value)</c>),
/// for the functions that ask for one.
/// </summary>
/// <remarks>
/// One per thread, in force from the call that gave it to that call's return:
/// those calls are wrapped in <see cref="Enter"/> and <see cref="Exit"/>. A pair
/// or conversion that asks for no value never reads it.
/// </remarks>
internal static class CallValue
{
    [ThreadStatic]
    private static object? _value;

    /// <summary>Puts <paramref name="value"/> in force and returns the one it replaces, for <see cref="Exit"/>.</summary>
    public static object? Enter(object? value)
    {
        object? outer = _value;
        _value = value;
        return outer;
    }

    /// <summary>Puts back what <see cref="Enter"/> returned.</summary>
    public static void Exit(object? outer) => _value = outer;

    /// <summary>The value of the call for a member of a pair that was set with a function that takes one.</summary>
    /// <exception cref="InvalidOperationException">There is none, or it is not a <typeparamref name="TContext"/>.</exception>
    public static TContext ForMember<TContext>(Type source, Type target, string member)
        => _value is TContext value
            ? value
            : throw Missing<TContext>($"{Pair(source, target)} sets {target.Name}.{member} with a function that needs");

    /// <summary>The value of the call for a registered conversion that takes one.</summary>
    /// <exception cref="InvalidOperationException">There is none, or it is not a <typeparamref name="TContext"/>.</exception>
    public static TContext ForConversion<TContext>(Type from, Type to)
        => _value is TContext value
            ? value
            : throw Missing<TContext>($"The conversion from {from.Name} to {to.Name} needs");

    private static string Pair(Type source, Type target) => $"Mapper<{source.Name}, {target.Name}>";

    private static InvalidOperationException Missing<TContext>(string who)
        => new(_value is null
            ? $"{who} a {typeof(TContext).Name}, and this call has no value. Make the call with With(...)."
            : $"{who} a {typeof(TContext).Name}, and the value of this call is a {_value.GetType().Name}. Make the call with With(...) and a {typeof(TContext).Name}.");
}
