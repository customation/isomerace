#if NETSTANDARD2_0
using System.Collections;

namespace System.Collections.Frozen
{
    /// <summary>
    /// A dictionary that is filled once and then only read. Where the runtime
    /// has its own type for this it arranges the keys for faster lookups; here
    /// it is an ordinary dictionary that nothing writes to.
    /// </summary>
    internal sealed class FrozenDictionary<TKey, TValue> : IReadOnlyDictionary<TKey, TValue>
        where TKey : notnull
    {
        private readonly Dictionary<TKey, TValue> _items;

        internal FrozenDictionary(Dictionary<TKey, TValue> items) => _items = items;

        public int Count => _items.Count;

        public IEnumerable<TKey> Keys => _items.Keys;

        public IEnumerable<TValue> Values => _items.Values;

        public TValue this[TKey key] => _items[key];

        public bool ContainsKey(TKey key) => _items.ContainsKey(key);

        public bool TryGetValue(TKey key, out TValue value) => _items.TryGetValue(key, out value!);

        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }

    internal static class FrozenDictionary
    {
        public static FrozenDictionary<TKey, TValue> ToFrozenDictionary<TKey, TValue>(
            this IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey>? comparer = null)
            where TKey : notnull
        {
            Dictionary<TKey, TValue> items = new(comparer);
            foreach (KeyValuePair<TKey, TValue> pair in source)
            {
                items[pair.Key] = pair.Value;
            }

            return new FrozenDictionary<TKey, TValue>(items);
        }
    }
}
#endif
