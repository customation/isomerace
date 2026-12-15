using System.Linq.Expressions;

namespace Customation.IsomerAce;

/// <summary>What a caller configured for one source/target pair.</summary>
internal sealed class MapOptions
{
    /// <summary>Nothing configured: what rows are mapped with.</summary>
    public static readonly MapOptions None = new();

    /// <summary>Per target member name, a <c>Func&lt;TSource, TMember&gt;</c> that supplies its value.</summary>
    public Dictionary<string, Delegate> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Per target member name, the expression form of its value, for members
    /// configured with one. Those also have their compiled function in <see cref="Values"/>.
    /// </summary>
    public Dictionary<string, LambdaExpression> Expressions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Target member names that are not to be assigned.</summary>
    public HashSet<string> Ignored { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Pairs to hand over to when the source is of a derived class, most derived first.</summary>
    public List<(Type Source, Type Target)> Derived { get; } = [];

    /// <summary>Whether a source object met twice in one mapping gives the same target object.</summary>
    public bool PreserveReferences { get; set; }
}
