using System.Collections;

namespace IsomerAce.UnitTests;

/// <summary>What the enumerators of the test sequences did, and when one is to fail.</summary>
internal sealed class SequenceCounts
{
    public int Opened { get; set; }

    public int Disposed { get; set; }

    /// <summary>The place at which an enumerator throws when it is moved there; -1 for never.</summary>
    public int FailAt { get; set; } = -1;
}

/// <summary>The cells of a list, as a struct that <c>foreach</c> takes: a struct enumerator, and a count.</summary>
internal readonly struct CellRun(Cell[] items, SequenceCounts? counts)
{
    public int Count => items.Length;

    public Enumerator GetEnumerator()
    {
        if (counts != null)
        {
            counts.Opened++;
        }

        return new Enumerator(items, counts);
    }

    internal struct Enumerator(Cell[] items, SequenceCounts? counts) : IEnumerator<Cell>
    {
        private int _index = -1;

        public readonly Cell Current => items[_index];

        readonly object IEnumerator.Current => items[_index];

        public bool MoveNext()
        {
            _index++;

            if (counts != null && _index == counts.FailAt)
            {
                throw new InvalidOperationException("the run broke");
            }

            return _index < items.Length;
        }

        public readonly void Reset() => throw new NotSupportedException();

        public readonly void Dispose()
        {
            if (counts != null)
            {
                counts.Disposed++;
            }
        }
    }
}

/// <summary>The cells of a list, as a struct without a count whose enumerator is a class.</summary>
internal readonly struct CellQueue(Cell[] items, SequenceCounts? counts)
{
    public Enumerator GetEnumerator()
    {
        if (counts != null)
        {
            counts.Opened++;
        }

        return new Enumerator(items, counts);
    }

    internal sealed class Enumerator(Cell[] items, SequenceCounts? counts) : IEnumerator<Cell>
    {
        private int _index = -1;

        public Cell Current => items[_index];

        object IEnumerator.Current => items[_index];

        public bool MoveNext()
        {
            _index++;

            if (counts != null && _index == counts.FailAt)
            {
                throw new InvalidOperationException("the queue broke");
            }

            return _index < items.Length;
        }

        public void Reset() => throw new NotSupportedException();

        public void Dispose()
        {
            if (counts != null)
            {
                counts.Disposed++;
            }
        }
    }
}

/// <summary>The members of a record cell, as a struct of entries: a struct enumerator, and a count.</summary>
internal readonly struct CellPairs(IReadOnlyList<KeyValuePair<string, Cell>> entries, SequenceCounts? counts)
{
    public int Count => entries.Count;

    public Enumerator GetEnumerator()
    {
        if (counts != null)
        {
            counts.Opened++;
        }

        return new Enumerator(entries, counts);
    }

    internal struct Enumerator(IReadOnlyList<KeyValuePair<string, Cell>> entries, SequenceCounts? counts) : IEnumerator<KeyValuePair<string, Cell>>
    {
        private int _index = -1;

        public readonly KeyValuePair<string, Cell> Current => entries[_index];

        readonly object IEnumerator.Current => entries[_index];

        public bool MoveNext()
        {
            _index++;

            if (counts != null && _index == counts.FailAt)
            {
                throw new InvalidOperationException("the pairs broke");
            }

            return _index < entries.Count;
        }

        public readonly void Reset() => throw new NotSupportedException();

        public readonly void Dispose()
        {
            if (counts != null)
            {
                counts.Disposed++;
            }
        }
    }
}

/// <summary>The members of a record cell, as a struct of entries without a count whose enumerator is a class.</summary>
internal readonly struct CellPairQueue(IReadOnlyList<KeyValuePair<string, Cell>> entries, SequenceCounts? counts)
{
    public Enumerator GetEnumerator()
    {
        if (counts != null)
        {
            counts.Opened++;
        }

        return new Enumerator(entries, counts);
    }

    internal sealed class Enumerator(IReadOnlyList<KeyValuePair<string, Cell>> entries, SequenceCounts? counts) : IEnumerator<KeyValuePair<string, Cell>>
    {
        private int _index = -1;

        public KeyValuePair<string, Cell> Current => entries[_index];

        object IEnumerator.Current => entries[_index];

        public bool MoveNext()
        {
            _index++;

            if (counts != null && _index == counts.FailAt)
            {
                throw new InvalidOperationException("the pair queue broke");
            }

            return _index < entries.Count;
        }

        public void Reset() => throw new NotSupportedException();

        public void Dispose()
        {
            if (counts != null)
            {
                counts.Disposed++;
            }
        }
    }
}

/// <summary>Reads of the cells the test sources have in common.</summary>
internal static class CellReads
{
    /// <summary>The cells of a list cell; any other kind is wrong.</summary>
    public static Cell[] Items(Cell cell)
        => cell.Kind == CellKind.List ? (Cell[])cell.Payload! : throw PlainCellSource.Wrong("A list", cell);

    /// <summary>The members of a record cell as entries; any other kind is wrong.</summary>
    public static KeyValuePair<string, Cell>[] Entries(Cell cell)
    {
        if (cell.Kind != CellKind.Record)
        {
            throw PlainCellSource.Wrong("A record", cell);
        }

        (string Name, Cell Value)[] members = ((string Name, Cell Value)[])cell.Payload!;
        KeyValuePair<string, Cell>[] entries = new KeyValuePair<string, Cell>[members.Length];

        for (int i = 0; i < members.Length; i++)
        {
            entries[i] = new KeyValuePair<string, Cell>(members[i].Name, members[i].Value);
        }

        return entries;
    }
}

/// <summary>
/// A source of cells that converts numbers and texts and registers no conversion to a sequence: the
/// sequences a test source registers are the only ones there are.
/// </summary>
internal class BareCellSource : Source<Cell>
{
    protected BareCellSource()
    {
        Convert<Cell, int>(static cell => cell.Kind == CellKind.Number ? checked((int)(long)cell.Payload!) : throw PlainCellSource.Wrong("A number", cell));
        Convert<Cell, string>(static cell => cell.Kind == CellKind.Text ? (string)cell.Payload! : throw PlainCellSource.Wrong("A text", cell));
    }

    public override string Description => "the record's members";

    public override bool PrefixedValues => false;

    protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
        => Try<string, Cell>(Member, names[0], $"Property '{char.ToLowerInvariant(names[0][0])}{names[0].Substring(1)}'");

    protected override bool IsNull(Cell item) => item.Kind == CellKind.Null;

    protected override string? NotAnObject(Cell item) => item.Kind == CellKind.Record ? null : $"A record is wanted, and this is a {item.Kind}.";

    private static bool Member(Cell item, string name, out Cell value)
    {
        if (item.Kind == CellKind.Record)
        {
            foreach ((string key, Cell member) in ((string Name, Cell Value)[])item.Payload!)
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = member;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
