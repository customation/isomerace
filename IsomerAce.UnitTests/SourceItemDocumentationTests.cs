using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>The example of "Items that are not objects" in docs/sources.md, as it is written there.</summary>
public sealed class SourceItemDocumentationTests
{
    public enum CellKind { Null, Number, Text, Record, List }

    public readonly record struct Cell(CellKind Kind, object? Payload);

    public sealed class Node
    {
        public string? Name { get; set; }

        public Node? Next { get; set; }

        public List<Node?> Kids { get; set; } = [];
    }

    public sealed class CellSource : Source<Cell>
    {
        public CellSource()
        {
            Convert<Cell, string>(static cell => cell.Kind == CellKind.Text ? (string)cell.Payload! : throw Wrong("A text", cell));
            Convert<Cell, IEnumerable<Cell>>(static cell => cell.Kind switch
            {
                CellKind.List => (Cell[])cell.Payload!,
                CellKind.Null => null!,
                _ => throw Wrong("A list", cell),
            });
        }

        public override bool PrefixedValues => false;

        protected override bool IsNull(Cell item) => item.Kind == CellKind.Null;

        protected override string? NotAnObject(Cell item)
            => item.Kind == CellKind.Record ? null : $"A record is wanted, and this is a {item.Kind}.";

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => Try<string, Cell>(Member, names[0], $"Property '{names[0]}'");

        private static bool Member(Cell item, string name, out Cell value)
        {
            foreach ((string key, Cell member) in (IEnumerable<(string, Cell)>)item.Payload!)
            {
                if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = member;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private static Exception Wrong(string wanted, Cell cell) => new FormatException($"{wanted} is wanted, and this is a {cell.Kind}.");
    }

    private static Cell Record(params (string, Cell)[] members) => new(CellKind.Record, members);

    private static Cell Text(string text) => new(CellKind.Text, text);

    [Fact]
    public void ACellThatIsNullGivesNullAndACellThatIsNoRecordFails()
    {
        CellSource source = new();

        Assert.Null(Mapper<Node>.Map(source.Item(new Cell(CellKind.Null, null))));

        Node node = Mapper<Node>.Map(source.Item(Record(
            ("Name", Text("a")),
            ("Next", new Cell(CellKind.Null, null)),
            ("Kids", new Cell(CellKind.List, new[] { new Cell(CellKind.Null, null), Record(("Name", Text("b"))) })))));

        Assert.Equal("a", node.Name);
        Assert.Null(node.Next);
        Assert.Null(node.Kids[0]);
        Assert.Equal("b", node.Kids[1]!.Name);

        DataException error = Assert.Throws<DataException>(() => Mapper<Node>.Map(source.Item(Record(("Next", new Cell(CellKind.Number, 1L))))));
        Assert.Equal("Property 'Next' could not be read into Node.Next (Node): A record is wanted, and this is a Number.", error.Message);

        error = Assert.Throws<DataException>(() => Mapper<Node>.Map(source.Item(Text("x"))));
        Assert.Equal("Node could not be read: A record is wanted, and this is a Text.", error.Message);
    }
}
