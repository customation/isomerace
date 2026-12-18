namespace IsomerAce.UnitTests;

/// <summary>What a <see cref="Cell"/> holds.</summary>
internal enum CellKind
{
    Null,
    Number,
    Text,
    Record,
    List,
}

/// <summary>Something a cell can be converted to, to see which type a member is given.</summary>
internal interface ICellLike
{
    int Version { get; }
}

/// <summary>What a conversion to <see cref="ICellLike"/> gives.</summary>
internal sealed class Converted(int version) : ICellLike
{
    public int Version => version;
}

/// <summary>
/// An item that is a struct: a kind and a payload. The default cell is a null
/// one, so that nothing about it is a null reference.
/// </summary>
internal readonly struct Cell : ICellLike
{
    private Cell(CellKind kind, object? payload, int version)
    {
        Kind = kind;
        Payload = payload;
        Version = version;
    }

    public CellKind Kind { get; }

    public object? Payload { get; }

    /// <summary>How many times a conversion has handed the cell on, times a hundred.</summary>
    public int Version { get; }

    public static Cell Null => default;

    public static Cell Number(long number) => new(CellKind.Number, number, 0);

    public static Cell Text(string text) => new(CellKind.Text, text, 0);

    public static Cell Record(params (string Name, Cell Value)[] members) => new(CellKind.Record, members, 0);

    public static Cell List(params Cell[] items) => new(CellKind.List, items, 0);

    public Cell WithVersion(int version) => new(Kind, Payload, version);
}

/// <summary>
/// A source of cells that overrides nothing: a null cell is an ordinary item
/// and any cell is read as an object.
/// </summary>
internal class PlainCellSource : Source<Cell>
{
    public PlainCellSource()
    {
        Convert<Cell, int>(static cell => cell.Kind == CellKind.Number ? checked((int)(long)cell.Payload!) : throw Wrong("A number", cell));
        Convert<Cell, string>(static cell => cell.Kind == CellKind.Text ? (string)cell.Payload! : throw Wrong("A text", cell));
        Convert<Cell, IEnumerable<Cell>>(static cell => cell.Kind switch
        {
            CellKind.List => (Cell[])cell.Payload!,
            CellKind.Null => null!,
            _ => throw Wrong("A list", cell),
        });
    }

    /// <summary>The kind of every cell a value was looked for in, in the order they were read.</summary>
    public List<CellKind> Looked { get; } = [];

    public override string Description => "the record's members";

    public override bool PrefixedValues => false;

    protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
        => Try<string, Cell>(Member, names[0], $"Property '{char.ToLowerInvariant(names[0][0])}{names[0].Substring(1)}'");

    private bool Member(Cell item, string name, out Cell value)
    {
        Looked.Add(item.Kind);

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

    internal static Exception Wrong(string wanted, Cell cell) => new FormatException($"{wanted} is wanted, and this is a {cell.Kind}.");
}

/// <summary>The same source, which says what a null cell is and refuses any cell that is no record.</summary>
internal class CellSource : PlainCellSource
{
    public int NullTests { get; private set; }

    public int Refusals { get; private set; }

    protected override bool IsNull(Cell item)
    {
        NullTests++;
        return item.Kind == CellKind.Null;
    }

    protected override string? NotAnObject(Cell item)
    {
        Refusals++;
        return item.Kind == CellKind.Record ? null : $"A record is wanted, and this is a {item.Kind}.";
    }
}

/// <summary>A cell source that reports a failure as an exception of its own.</summary>
internal sealed class CellException(string message, Exception inner) : Exception(message, inner);

internal sealed class LoudCellSource : CellSource
{
    protected override Exception Failed(Exception error, string what) => new CellException($"cell: {what}: {error.Message}", error);
}

internal sealed class CellNode
{
    public string? Name { get; set; }

    public int Size { get; set; }

    public CellNode? Next { get; set; }

    public List<CellNode?> Kids { get; set; } = [];
}

/// <summary>A nested object the constructor makes.</summary>
internal sealed class CellHolder
{
    public CellNode Inner { get; set; } = new() { Name = "made" };

    public List<int> Numbers { get; set; } = [7];
}

/// <summary>An object with nothing a mapper can set.</summary>
internal readonly struct CellHollow
{
}

internal sealed class CellHollowHolder
{
    public CellHollow Hollow { get; set; }
}

/// <summary>Every kind of collection of every kind of element.</summary>
internal sealed class CellCollections
{
    public List<CellNode?> NodeList { get; set; } = [];

    public CellNode?[] NodeArray { get; set; } = [];

    public HashSet<CellNode?> NodeSet { get; set; } = [];

    public List<int?> MaybeList { get; set; } = [];

    public int?[] MaybeArray { get; set; } = [];

    public HashSet<int?> MaybeSet { get; set; } = [];

    public List<string?> WordList { get; set; } = [];

    public string?[] WordArray { get; set; } = [];

    public HashSet<string?> WordSet { get; set; } = [];

    public List<int> NumberList { get; set; } = [];

    public int[] NumberArray { get; set; } = [];

    public HashSet<int> NumberSet { get; set; } = [];

    public List<List<int>> Rows { get; set; } = [];
}
