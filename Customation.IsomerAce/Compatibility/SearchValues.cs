#if NETSTANDARD2_0
namespace System.Buffers
{
    /// <summary>
    /// A fixed set of bytes to look for in a span. Where the runtime has its own
    /// type for this it compiles the set to vector code; here the set is two or
    /// three bytes, which the span search handles directly, or a longer list.
    /// </summary>
    internal sealed class SearchValues<T> where T : IEquatable<T>
    {
        internal SearchValues(T[] values) => Values = values;

        internal T[] Values { get; }
    }

    internal static class SearchValues
    {
        public static SearchValues<byte> Create(ReadOnlySpan<byte> values) => new(values.ToArray());
    }
}

namespace Customation.IsomerAce
{
    internal static class SearchValuesExtensions
    {
        extension(Span<byte> span)
        {
            public int IndexOfAny(System.Buffers.SearchValues<byte> values) => ((ReadOnlySpan<byte>)span).IndexOfAny(values);
        }

        extension(ReadOnlySpan<byte> span)
        {
            public int IndexOfAny(System.Buffers.SearchValues<byte> values)
            {
                byte[] set = values.Values;
                return set.Length switch
                {
                    2 => span.IndexOfAny(set[0], set[1]),
                    3 => span.IndexOfAny(set[0], set[1], set[2]),
                    _ => span.IndexOfAny(new ReadOnlySpan<byte>(set)),
                };
            }
        }
    }
}
#endif
