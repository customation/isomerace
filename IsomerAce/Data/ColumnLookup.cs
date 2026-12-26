namespace IsomerAce.Data;

/// <summary>A column of a result: its name and the type of its values.</summary>
internal readonly record struct Column(string Name, Type Type);

/// <summary>
/// Finds columns by name. An exact match (ignoring case) wins, and of names that
/// differ only in case the one that is written the same; failing that,
/// a match that also ignores underscores, so <c>user_id</c> fills <c>UserId</c>.
/// When a result has a name twice, the first column is the one found.
/// </summary>
internal sealed class ColumnLookup
{
    private readonly Dictionary<string, int> _same = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _loose = new(StringComparer.OrdinalIgnoreCase);

    public ColumnLookup(Column[] columns)
    {
        for (int i = 0; i < columns.Length; i++)
        {
            _same.TryAdd(columns[i].Name, i);
            _exact.TryAdd(columns[i].Name, i);
            _loose.TryAdd(SourceBinding.Loose(columns[i].Name), i);
        }
    }

    /// <summary>The ordinal of the first of <paramref name="names"/> that is a column, or -1.</summary>
    public int Find(IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            if (_same.TryGetValue(name, out int ordinal) || _exact.TryGetValue(name, out ordinal))
            {
                return ordinal;
            }
        }

        foreach (string name in names)
        {
            if (_loose.TryGetValue(SourceBinding.Loose(name), out int ordinal))
            {
                return ordinal;
            }
        }

        return -1;
    }
}
