#if NETSTANDARD2_0
using System.Collections;
using System.Reflection;

namespace System.Collections.Generic
{
    /// <summary>A set that can only be read. Only the interface exists here: no type of this runtime implements it.</summary>
    internal interface IReadOnlySet<T> : IReadOnlyCollection<T>
    {
        bool Contains(T item);

        bool IsProperSubsetOf(IEnumerable<T> other);

        bool IsProperSupersetOf(IEnumerable<T> other);

        bool IsSubsetOf(IEnumerable<T> other);

        bool IsSupersetOf(IEnumerable<T> other);

        bool Overlaps(IEnumerable<T> other);

        bool SetEquals(IEnumerable<T> other);
    }
}

namespace Customation.IsomerAce
{
    internal static class CollectionMembers
    {
        extension<TKey, TValue>(Dictionary<TKey, TValue> dictionary)
            where TKey : notnull
        {
            public bool TryAdd(TKey key, TValue value)
            {
                if (dictionary.ContainsKey(key))
                {
                    return false;
                }

                dictionary.Add(key, value);
                return true;
            }
        }

        extension<TKey, TValue>(IReadOnlyDictionary<TKey, TValue> dictionary)
        {
            public TValue? GetValueOrDefault(TKey key) => dictionary.TryGetValue(key, out TValue? value) ? value : default;
        }

        extension<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
        {
            public void Deconstruct(out TKey key, out TValue value)
            {
                key = pair.Key;
                value = pair.Value;
            }
        }

        extension(Span<MemberInfo> span)
        {
            /// <summary>Whether the two spans hold the same members in the same order.</summary>
            public bool SequenceEqual(ReadOnlySpan<MemberInfo> other)
            {
                if (span.Length != other.Length)
                {
                    return false;
                }

                for (int i = 0; i < span.Length; i++)
                {
                    if (!EqualityComparer<MemberInfo>.Default.Equals(span[i], other[i]))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        extension<T>(IEnumerable<T> source)
        {
            /// <summary>The number of items when the source knows it without being walked.</summary>
            public bool TryGetNonEnumeratedCount(out int count)
            {
                ArgumentNullException.ThrowIfNull(source);
                switch (source)
                {
                    case ICollection<T> generic:
                        count = generic.Count;
                        return true;

                    case ICollection plain:
                        count = plain.Count;
                        return true;

                    default:
                        count = 0;
                        return false;
                }
            }
        }
    }
}
#endif
