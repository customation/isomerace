#if NETSTANDARD2_0
namespace System;

/// <summary>Combines the hash codes of a few values into one.</summary>
internal static class HashCode
{
    public static int Combine<T1, T2>(T1 value1, T2 value2)
    {
        unchecked
        {
            int hash = (int)2166136261;
            hash = (hash ^ (value1?.GetHashCode() ?? 0)) * 16777619;
            hash = (hash ^ (value2?.GetHashCode() ?? 0)) * 16777619;
            return hash;
        }
    }
}
#endif
