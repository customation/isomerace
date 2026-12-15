using System.Linq.Expressions;

namespace Customation.IsomerAce;

/// <summary>
/// Configures how a <typeparamref name="TSource"/> maps to a <typeparamref name="TTarget"/>.
/// </summary>
public sealed class MapConfiguration<TSource, TTarget>
{
    private readonly MapOptions _options;

    internal MapConfiguration(MapOptions options) => _options = options;

    /// <summary>
    /// Fills a target member with what <paramref name="value"/> returns for the source.
    /// </summary>
    /// <param name="member">The target member, as <c>target => target.Member</c>.</param>
    /// <param name="value">Computes the member's value from the source.</param>
    public MapConfiguration<TSource, TTarget> Set<TMember>(
        Expression<Func<TTarget, TMember>> member, Func<TSource, TMember> value)
    {
        _options.Values[MemberName(member)] = value;
        return this;
    }

    /// <summary>
    /// Fills a target member with the value of an expression on the source.
    /// As <see cref="Set"/>, and usable in <see cref="Mapper{TSource, TTarget}.Projection"/>
    /// too, where a query provider translates the expression. An expression
    /// cannot hold everything a function can (no <c>?.</c>, no statements).
    /// </summary>
    /// <param name="member">The target member, as <c>target => target.Member</c>.</param>
    /// <param name="value">Computes the member's value from the source.</param>
    public MapConfiguration<TSource, TTarget> SetExpression<TMember>(
        Expression<Func<TTarget, TMember>> member, Expression<Func<TSource, TMember>> value)
    {
        string name = MemberName(member);
        _options.Expressions[name] = value;
        _options.Values[name] = value.Compile();
        return this;
    }

    /// <summary>Leaves a target member alone.</summary>
    /// <param name="member">The target member, as <c>target => target.Member</c>.</param>
    public MapConfiguration<TSource, TTarget> Ignore<TMember>(Expression<Func<TTarget, TMember>> member)
    {
        _options.Ignored.Add(MemberName(member));
        return this;
    }

    /// <summary>
    /// Maps a source that is in fact a <typeparamref name="TDerivedSource"/>
    /// to a <typeparamref name="TDerivedTarget"/>, through that pair's own
    /// mapper: a <c>Circle</c> among <c>Shape</c>s becomes a <c>CircleDto</c>.
    /// Holds wherever this pair is used, in members and collections too. With
    /// an abstract target, a source that no derived pair takes is an error.
    /// </summary>
    public MapConfiguration<TSource, TTarget> Derived<TDerivedSource, TDerivedTarget>()
        where TDerivedSource : class, TSource
        where TDerivedTarget : TTarget
    {
        if (typeof(TDerivedSource) == typeof(TSource))
        {
            throw new ArgumentException($"{typeof(TSource).Name} is not derived from itself.");
        }

        // A class goes before the classes it derives from, so the closest match is tried first.
        int index = _options.Derived.FindIndex(pair => pair.Source.IsAssignableFrom(typeof(TDerivedSource)));
        _options.Derived.Insert(index < 0 ? _options.Derived.Count : index, (typeof(TDerivedSource), typeof(TDerivedTarget)));
        return this;
    }

    /// <summary>
    /// Makes one target per source object within a mapping call, however
    /// often the source is reached. Needed for graphs with cycles (a child
    /// that points back at its parent), which otherwise never end; set it on
    /// a pair that every cycle passes through. It costs a lookup per object.
    /// </summary>
    public MapConfiguration<TSource, TTarget> PreserveReferences()
    {
        _options.PreserveReferences = true;
        return this;
    }

    private static string MemberName<TMember>(Expression<Func<TTarget, TMember>> member)
    {
        Expression body = member.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert
            ? convert.Operand
            : member.Body;

        return body is MemberExpression { Expression: ParameterExpression } access
            ? access.Member.Name
            : throw new ArgumentException($"'{member}' does not name a member of {typeof(TTarget).Name}.", nameof(member));
    }
}
