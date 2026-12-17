namespace Customation.IsomerAce;

/// <summary>
/// One value a <see cref="Source{TItem}"/> has: how to read it, how to tell
/// that it is missing, what else it can be read as. Immutable: each method
/// gives a new value.
/// </summary>
/// <remarks>
/// Two values are equal when they are read the same way: the same functions
/// (<see cref="Delegate.Equals(object)"/>), equal arguments, the same checks and
/// alternatives in the same order, the same <see cref="At"/>. The description
/// does not take part. The engine relies on this to know that two finds of a
/// name are one value.
/// </remarks>
/// <typeparam name="TItem">The kind of item the value is read from.</typeparam>
public sealed class SourceValue<TItem> : IEquatable<SourceValue<TItem>>
{
    /// <summary>How the value is read.</summary>
    internal enum ReadKind
    {
        /// <summary>The item itself.</summary>
        Item,

        /// <summary>A function of the item that always gives a value, unless a check says it is missing.</summary>
        Of,

        /// <summary>A function of the item that says whether there is a value.</summary>
        Try,
    }

    private static readonly ValueRead[] None = [];

    internal SourceValue(string description, Type type, ReadKind kind, ValueRead? read)
        : this(description, type, kind, read, None, None, 0)
    {
    }

    private SourceValue(
        string description, Type type, ReadKind kind, ValueRead? read, ValueRead[] missing, ValueRead[] alternatives, int order)
    {
        Description = description;
        Type = type;
        Kind = kind;
        Read = read;
        Missing = missing;
        Alternatives = alternatives;
        Order = order;
    }

    /// <summary>The value in words, to start an error message with: "Field 'Born' at 36".</summary>
    public string Description { get; }

    /// <summary>The type the read gives.</summary>
    public Type Type { get; }

    internal ReadKind Kind { get; }

    /// <summary>The call that gives the value; null for the item itself.</summary>
    internal ValueRead? Read { get; }

    /// <summary>The checks that say the value is missing, in the order they were added.</summary>
    internal ValueRead[] Missing { get; }

    /// <summary>Other ways to read the value, in the order they were added.</summary>
    internal ValueRead[] Alternatives { get; }

    /// <summary>Where the value comes in the source's reading order.</summary>
    internal int Order { get; }

    /// <summary>The same value, missing when <paramref name="missing"/> says so for the item (a blank field).</summary>
    /// <param name="missing">Whether the value is missing from an item.</param>
    /// <exception cref="ArgumentNullException"><paramref name="missing"/> is null.</exception>
    public SourceValue<TItem> Unless(Func<TItem, bool> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        return Add(new ValueRead(missing, typeof(bool), null));
    }

    /// <summary>As <see cref="Unless(Func{TItem, bool})"/>, with an argument that is fixed when the value is described.</summary>
    /// <param name="missing">Whether the value is missing from an item.</param>
    /// <param name="argument">What <paramref name="missing"/> is given besides the item.</param>
    /// <exception cref="ArgumentNullException"><paramref name="missing"/> is null.</exception>
    public SourceValue<TItem> Unless<TArgument>(Func<TItem, TArgument, bool> missing, TArgument argument)
    {
        ArgumentNullException.ThrowIfNull(missing);
        return Add(new ValueRead(missing, typeof(bool), new ValueArgument<TArgument>(argument)));
    }

    /// <summary>
    /// Another way to read the same value, used when a member wants exactly
    /// <typeparamref name="T"/> (the field parsed as an int, with no string in between).
    /// </summary>
    /// <remarks>
    /// The alternative gives the value; whether the value is missing is still
    /// decided as before. For a value made with a <see cref="TryRead{TItem, T}"/>
    /// that call is made too, so an alternative saves most where there is a
    /// check (<see cref="Unless(Func{TItem, bool})"/>) instead.
    /// </remarks>
    /// <param name="read">Reads the value as <typeparamref name="T"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> is null.</exception>
    public SourceValue<TItem> Or<T>(Func<TItem, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return Alternative(new ValueRead(read, typeof(T), null));
    }

    /// <summary>As <see cref="Or{T}(Func{TItem, T})"/>, with an argument that is fixed when the value is described.</summary>
    /// <param name="read">Reads the value as <typeparamref name="T"/>.</param>
    /// <param name="argument">What <paramref name="read"/> is given besides the item.</param>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> is null.</exception>
    public SourceValue<TItem> Or<TArgument, T>(Func<TItem, TArgument, T> read, TArgument argument)
    {
        ArgumentNullException.ThrowIfNull(read);
        return Alternative(new ValueRead(read, typeof(T), new ValueArgument<TArgument>(argument)));
    }

    /// <summary>
    /// Where the value comes in the source's reading order. Used when the source
    /// <see cref="Source{TItem}.ReadsInOrder"/>: the values are then read in this order.
    /// </summary>
    /// <param name="order">The position, counted from 0.</param>
    public SourceValue<TItem> At(int order) => new(Description, Type, Kind, Read, Missing, Alternatives, order);

    /// <inheritdoc/>
    public bool Equals(SourceValue<TItem>? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Kind == other.Kind
            && Order == other.Order
            && (Read == null ? other.Read == null : other.Read != null && Read.SameAs(other.Read))
            && SameReads(Missing, other.Missing)
            && SameReads(Alternatives, other.Alternatives);
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is SourceValue<TItem> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Read?.Hash() ?? 0, Order);

    /// <summary>The item itself, for a source whose items are the values (a number read from a string).</summary>
    internal static SourceValue<TItem> OfItem(string description) => new(description, typeof(TItem), ReadKind.Item, null);

    private SourceValue<TItem> Add(ValueRead missing)
        => new(Description, Type, Kind, Read, [.. Missing, missing], Alternatives, Order);

    private SourceValue<TItem> Alternative(ValueRead alternative)
        => new(Description, Type, Kind, Read, Missing, [.. Alternatives, alternative], Order);

    private static bool SameReads(ValueRead[] first, ValueRead[] second)
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (int i = 0; i < first.Length; i++)
        {
            if (!first[i].SameAs(second[i]))
            {
                return false;
            }
        }

        return true;
    }
}
