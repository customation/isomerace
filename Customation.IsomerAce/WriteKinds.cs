namespace Customation.IsomerAce;

/// <summary>
/// Where a target meets a source whose type does not say what it holds: a
/// reader, a record, a row, a table, or an object declared as
/// <see cref="object"/>. The shape of such an item is only known from the
/// item, so a target cannot choose what to write from the type alone: a
/// <see cref="SourceKind"/> looks the shape up, and the target keeps the
/// methods it compiled for each.
/// </summary>
internal static class WriteKinds
{
    /// <summary>Whether items declared as <paramref name="type"/> have a shape that is only known from the item.</summary>
    public static bool IsKind(Type type) => type == typeof(object) || SourceKinds.Find(type) != null;

    /// <summary>What a method for a source that is one item of a kind throws when it holds many.</summary>
    public static Exception HoldsMany(string name)
        => new InvalidOperationException($"{Capitalized(name)} holds many items. Use WriteAll.");

    /// <summary>What <c>WriteAll</c> throws for a source that is one item.</summary>
    public static Exception OneItem(string name)
        => new InvalidOperationException($"{Capitalized(name)} is one item. Use Write.");

    /// <summary>What <c>Names</c> and <c>Unwritten</c> throw for such a type when no item is given.</summary>
    public static Exception NeedsItem(Type type)
        => new InvalidOperationException(
            $"What a value of type {type.Name} writes is only known from an item. Pass one: Names(item), Unwritten(item).");

    private static string Capitalized(string name) => char.ToUpperInvariant(name[0]) + name[1..];
}

/// <summary>
/// The method for a source of a kind, made for a type that is only known as a
/// <see cref="Type"/>: a collection with elements of that kind, a member that
/// is a row.
/// </summary>
internal abstract class KindWrites<TWriter, TName>
{
    /// <summary>A holder for the method that writes one item of the kind.</summary>
    public abstract WriterMethod One();

    /// <summary>A holder for the kind <paramref name="kind"/> found for <paramref name="type"/>.</summary>
    public static KindWrites<TWriter, TName> For(WriteTable<TWriter, TName> table, Type type, SourceKind kind)
        => (KindWrites<TWriter, TName>)Activator.CreateInstance(typeof(KindWrites<,,>).MakeGenericType(typeof(TWriter), typeof(TName), type), table, kind)!;
}

/// <summary>The methods a kind has for a source declared as <typeparamref name="TSource"/>.</summary>
internal sealed class KindWrites<TWriter, TName, TSource>(WriteTable<TWriter, TName> table, SourceKind kind) : KindWrites<TWriter, TName>
{
    public override WriterMethod One()
    {
        Action<TSource, TWriter> write = kind.WriteOne<TSource, TWriter, TName>(table) ?? throw WriteKinds.HoldsMany(kind.Name);
        WriterMethod method = WriterMethod.Create(typeof(Action<TSource, TWriter>));
        method.Set(write);
        return method;
    }
}
