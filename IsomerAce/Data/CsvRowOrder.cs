using System.Buffers;

namespace IsomerAce.Data;

/// <summary>
/// Puts the fields of a row in the order of the columns, where the row has the names of the header in another
/// order: each field from the first one that is out of its place is noted with its column as it is written, and
/// moved there when the row ends. One serves every row of a call, and a row allocates nothing.
/// </summary>
internal sealed class CsvRowOrder(string[] names)
{
    /// <summary>The first column of each name, for a row whose order is not that of the row before it.</summary>
    private readonly Dictionary<string, int> _columns = Columns(names);

    /// <summary>For each column, which of the noted fields is its own, counted from 1; 0 for none.</summary>
    private readonly int[] _fields = new int[names.Length];

    /// <summary>Where each noted field begins in the buffer.</summary>
    private readonly int[] _starts = new int[names.Length];

    /// <summary>The column of each noted field; after a row, that of the row before.</summary>
    private readonly int[] _placed = new int[names.Length];

    /// <summary>The column of the first field that is noted: the fields before it are in their places.</summary>
    private int _first;

    /// <summary>How many fields are noted.</summary>
    private int _count;

    /// <summary>Begins to note the fields of a row, the first <paramref name="inPlace"/> of which are under their own columns.</summary>
    public void Begin(int inPlace)
    {
        _first = inPlace;
        _count = 0;
        Array.Clear(_fields, 0, _fields.Length);
    }

    /// <summary>Finds the column for the next field; false where no column of the name is left.</summary>
    public bool TryPlace(string name)
    {
        // Rows of one origin mostly have one order: the column that was next in the row before is looked at first.
        int next = _count < _placed.Length ? _placed[_count] : 0;

        if (!IsFree(next, name) && (!_columns.TryGetValue(name, out next) || !IsFree(next, name)))
        {
            // Of columns with one name, the first that has no field.
            for (next = 0; next < names.Length && !IsFree(next, name); next++)
            {
            }

            if (next == names.Length)
            {
                return false;
            }
        }

        _placed[_count] = next;
        _fields[next] = ++_count;
        return true;
    }

    private bool IsFree(int column, string name)
        => (uint)(column - _first) < (uint)(names.Length - _first) && _fields[column] == 0 && string.Equals(names[column], name, StringComparison.Ordinal);

    /// <summary>Notes where the field that was placed last begins.</summary>
    public void Began(int start) => _starts[_count - 1] = start;

    /// <summary>The first column that has no field.</summary>
    public int FirstEmpty() => Array.IndexOf(_fields, 0, _first);

    /// <summary>Puts the noted fields, the last of which ends where <paramref name="buffer"/> does, in the order of the columns.</summary>
    public void Sort(Utf8Buffer buffer)
    {
        int from = _starts[0];
        int length = buffer.Count - from;
        byte[] held = ArrayPool<byte>.Shared.Rent(length);
        Span<byte> row = buffer.Last(length);
        row.CopyTo(held);

        // Between two fields is the delimiter, which is one byte.
        byte delimiter = _count > 1 ? held[_starts[1] - from - 1] : default;
        int to = 0;

        for (int column = _first; column < names.Length; column++)
        {
            int field = _fields[column] - 1;
            int start = _starts[field] - from;
            int end = field + 1 < _count ? _starts[field + 1] - from - 1 : length;

            if (column > _first)
            {
                row[to++] = delimiter;
            }

            held.AsSpan(start, end - start).CopyTo(row[to..]);
            to += end - start;
        }

        ArrayPool<byte>.Shared.Return(held);
    }

    private static Dictionary<string, int> Columns(string[] names)
    {
        Dictionary<string, int> columns = new(names.Length, StringComparer.Ordinal);

        for (int i = names.Length - 1; i >= 0; i--)
        {
            columns[names[i]] = i;
        }

        return columns;
    }
}
