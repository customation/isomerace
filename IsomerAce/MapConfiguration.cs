using System.Linq.Expressions;

namespace IsomerAce;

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
        string name = MemberName(member);
        _options.Values[name] = value;
        _options.Contexts.Remove(name);
        return this;
    }

    /// <summary>
    /// Fills a target member with what <paramref name="value"/> returns for the
    /// source and the value the mapping call was made with, for a function that
    /// needs more than the source (lookups, a tenant, a clock). The call is made
    /// with <see cref="Mapper{TSource, TTarget}.With"/>, and the value reaches this
    /// function wherever the pair is used, in members and collections too.
    /// A call with no value, or one that is not a <typeparamref name="TContext"/>
    /// (the class itself, a class derived from it, or an interface it
    /// implements), is an error when the function is called. Not usable in
    /// <see cref="Mapper{TSource, TTarget}.Projection"/>.
    /// </summary>
    /// <param name="member">The target member, as <c>target => target.Member</c>.</param>
    /// <param name="value">Computes the member's value from the source and the value of the call.</param>
    public MapConfiguration<TSource, TTarget> Set<TContext, TMember>(
        Expression<Func<TTarget, TMember>> member, Func<TSource, TContext, TMember> value)
    {
        string name = MemberName(member);
        _options.Values[name] = (TSource source) => value(source, CallValue.ForMember<TContext>(typeof(TSource), typeof(TTarget), name));
        _options.Contexts[name] = typeof(TContext);
        _options.Expressions.Remove(name);
        return this;
    }

    /// <summary>
    /// Fills a target member with the value of an expression on the source.
    /// As <see cref="Set{TMember}(Expression{Func{TTarget, TMember}}, Func{TSource, TMember})"/>, and usable in <see cref="Mapper{TSource, TTarget}.Projection"/>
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
        _options.Contexts.Remove(name);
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

    /// <summary>
    /// Gives each collection member whose source value would be passed on as
    /// it is (a <c>List&lt;Step&gt;</c> to a <c>List&lt;Step&gt;</c>, as in a class
    /// mapped to itself) a collection of its own, with the same elements. The
    /// kind is the one the engine builds for the member's type: a list for a
    /// list or any of its interfaces, an array, a <see cref="HashSet{T}"/>, a
    /// <see cref="Dictionary{TKey, TValue}"/>. A set and a dictionary keep the comparer
    /// of the original when it is a <see cref="HashSet{T}"/> or a
    /// <see cref="Dictionary{TKey, TValue}"/>. The elements are passed on as they are, also
    /// those that are collections themselves. A <see cref="string"/> and a
    /// <c>byte[]</c> are single values, not collections. A member of a collection type that
    /// the engine cannot build (a class of your own, an immutable collection) is an
    /// error when the pair is compiled: give it a value with
    /// <see cref="Set{TMember}(Expression{Func{TTarget, TMember}}, Func{TSource, TMember})"/>, or leave it alone with <see cref="Ignore{TMember}"/>.
    /// Holds for this pair only, for created and filled targets and for constructor
    /// parameters. Members set with <see cref="Set{TMember}(Expression{Func{TTarget, TMember}}, Func{TSource, TMember})"/>,
    /// nested objects and queries (<see cref="Mapper{TSource, TTarget}.Projection"/>) are not affected.
    /// </summary>
    public MapConfiguration<TSource, TTarget> CopyCollections()
    {
        _options.CopyCollections = true;
        return this;
    }

    /// <summary>
    /// Gives each collection member whose source value is null an empty
    /// collection of the member's kind (see <see cref="CopyCollections"/>), also
    /// where the member and the source differ in type and a null is passed on as
    /// null otherwise. A filled target (<c>Map(source, target)</c>) gets the empty
    /// collection in place of what it held, as a created one has it. A source value
    /// that is not null is mapped as it is without this. A member of a collection type that the engine cannot
    /// build is an error when the pair is compiled. Holds for this pair only, for
    /// constructor parameters too; not for members set with
    /// <see cref="Set{TMember}(Expression{Func{TTarget, TMember}}, Func{TSource, TMember})"/>,
    /// and not in queries (<see cref="Mapper{TSource, TTarget}.Projection"/>).
    /// </summary>
    public MapConfiguration<TSource, TTarget> EmptyCollectionsForNull()
    {
        _options.EmptyCollectionsForNull = true;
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
