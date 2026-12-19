namespace IsomerAce.Data;

/// <summary>Publishes a bounded snapshot, newest first, without changing the snapshot readers hold.</summary>
internal static class ShapeCache
{
    private const int Capacity = 128;

    /// <summary>Evicts only the oldest insertion when full. Hits need no lock or bookkeeping.</summary>
    public static T[] Add<T>(T[] entries, T added)
    {
        T[] next = new T[Math.Min(entries.Length + 1, Capacity)];
        next[0] = added;
        Array.Copy(entries, 0, next, 1, next.Length - 1);
        return next;
    }
}
