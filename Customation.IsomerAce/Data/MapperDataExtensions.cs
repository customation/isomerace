using System.Data.Common;

namespace Customation.IsomerAce.Data;

/// <summary>
/// What <see cref="Mapper{TTarget}"/> can do with database sources beyond
/// what the engine knows. Seen where this namespace is imported.
/// </summary>
public static class MapperDataExtensions
{
    extension<TTarget>(Mapper<TTarget>)
    {
        /// <summary>Creates a <typeparamref name="TTarget"/> from each remaining row of <paramref name="reader"/>, awaiting the reads.</summary>
        public static Task<List<TTarget>> MapAllAsync(DbDataReader reader, CancellationToken cancellationToken = default)
            => RowMappers<TTarget>.MapAllAsync(reader, cancellationToken);
    }
}
