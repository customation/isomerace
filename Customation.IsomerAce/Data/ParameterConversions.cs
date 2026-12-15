using System.Data;
using System.Data.Common;

namespace Customation.IsomerAce.Data;

/// <summary>How values of your own types, and of types a provider guesses wrong, are passed to the database.</summary>
public static class ParameterConversions
{
    /// <summary>
    /// Registers how a parameter value of type <typeparamref name="T"/> is
    /// passed to the database: as what <paramref name="convert"/> returns.
    /// The counterpart of <see cref="MapperConversions.Add"/> for the way in.
    /// </summary>
    /// <remarks>Register at start-up, before the first query that passes such a value.</remarks>
    public static void Add<T, TDatabase>(Func<T, TDatabase> convert) => ParameterBinder.AddConverter(convert);

    /// <summary>
    /// Sets the database type that parameters holding a <typeparamref name="T"/>
    /// are given. Without it the provider chooses, which is usually right. The
    /// known case where it is not: SQL Server takes a <see cref="DateTime"/> as
    /// <c>datetime</c> and so rounds it to about 3 ms; for <c>datetime2</c>
    /// columns call <c>UseType&lt;DateTime&gt;(DbType.DateTime2)</c>.
    /// </summary>
    /// <remarks>
    /// A type given for one parameter through <see cref="QueryParameters"/> takes precedence.
    /// </remarks>
    public static void UseType<T>(DbType dbType) => ParameterBinder.UseType<DbParameter, T>(dbType);

    /// <summary>
    /// As <see cref="UseType{T}(DbType)"/>, for one provider only:
    /// <typeparamref name="TParameter"/> is that provider's parameter class,
    /// as in <c>UseType&lt;SqlParameter, DateTime&gt;(DbType.DateTime2)</c>.
    /// For programs that talk to more than one kind of database.
    /// </summary>
    public static void UseType<TParameter, T>(DbType dbType) where TParameter : DbParameter
        => ParameterBinder.UseType<TParameter, T>(dbType);
}
