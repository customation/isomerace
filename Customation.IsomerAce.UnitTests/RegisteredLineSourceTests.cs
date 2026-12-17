using System.Globalization;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A source registered for a type of its own that folds: the lines of a joined
/// export, folded by <c>Mapper</c> as the rows of a join are, and a source that
/// names the values it has, so that a member without one is unmapped.
/// </summary>
public sealed class RegisteredLineSourceTests
{
    /// <summary>One line of an export. A type of this class's own, since the registry holds for the whole process.</summary>
    public sealed class ExportLine(string text)
    {
        public string Text => text;
    }

    private sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Summary
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public string? Remark { get; set; }
    }

    private readonly record struct Field(string Name, int Start, int Width);

    private sealed class ExportSource : Source<ExportLine>
    {
        private static readonly Field[] Layout =
        [
            new("Id", 0, 3), new("Customer", 3, 8), new("LinesId", 11, 3), new("LinesProduct", 14, 8),
        ];

        public override bool Folds => true;

        protected override SourceValue<ExportLine>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                foreach (Field field in Layout)
                {
                    if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Of<Field, string>(Text, field, $"Field '{field.Name}'")
                            .Unless(IsBlank, field)
                            .Or<Field, int>(ToInt, field);
                    }
                }
            }

            return null;
        }

        private static string Text(ExportLine line, Field field) => line.Text.Substring(field.Start, field.Width).Trim();

        private static bool IsBlank(ExportLine line, Field field) => Text(line, field).Length == 0;

        private static int ToInt(ExportLine line, Field field) => int.Parse(Text(line, field), CultureInfo.InvariantCulture);
    }

    static RegisteredLineSourceTests()
    {
        MapperSources.Add(new ExportSource());
    }

    private static ExportLine Row(string id, string customer, string lineId, string product)
        => new(id.PadRight(3) + customer.PadRight(8) + lineId.PadRight(3) + product.PadRight(8));

    private static readonly ExportLine[] Export =
    [
        Row("1", "Ada", "10", "Bolt"),
        Row("2", "Bob", "", ""),
        Row("1", "Ada", "11", "Nut"),
    ];

    [Fact]
    public void MapperFoldsTheLinesOfAListByTheirKey()
    {
        List<Order> orders = Mapper<Order>.MapAll(Export);

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal([10, 11], orders[0].Lines.Select(line => line.Id));
        Assert.Equal(["Bolt", "Nut"], orders[0].Lines.Select(line => line.Product));
        Assert.Empty(orders[1].Lines);
    }

    [Fact]
    public void MapperFoldsTheLinesOfAListDeclaredAsObject()
    {
        List<Order> orders = Mapper<Order>.MapAll((object)Export);

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal(2, orders[0].Lines.Count);
    }

    [Fact]
    public void ThePairFoldsToo()
    {
        List<Order> orders = Mapper<ExportLine, Order>.MapAll(Export);

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal(2, orders[0].Lines.Count);
    }

    [Fact]
    public void OneLineGivesTheOrderWithTheOneLineItHolds()
    {
        Order order = Mapper<Order>.Map(Export[2]);

        Assert.Equal(1, order.Id);
        Assert.Equal([11], order.Lines.Select(line => line.Id));
    }

    [Fact]
    public void AnOrderIsFilledFromALineWithoutTouchingItsLines()
    {
        Order existing = new() { Lines = [new Line { Id = 99 }] };

        Mapper<Order>.Map(Export[0], existing);

        Assert.Equal("Ada", existing.Customer);
        Assert.Equal([99], existing.Lines.Select(line => line.Id));
    }

    [Fact]
    public void AMemberTheSourceHasNoValueForIsUnmapped()
    {
        Assert.Equal(["Remark"], Mapper<ExportLine, Summary>.UnmappedMembers);
    }

    [Fact]
    public void AssertMappedNamesTheUnmappedMembers()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<ExportLine, Summary>.AssertMapped());

        Assert.Equal("ExportLine does not fill these members of Summary: Remark. Give them a source, or Ignore them.", error.Message);
    }

    [Fact]
    public void AMemberTheSourceHasNoValueForIsLeftAlone()
    {
        Summary summary = Mapper<Summary>.Map(Export[0]);

        Assert.Equal(1, summary.Id);
        Assert.Equal("Ada", summary.Customer);
        Assert.Null(summary.Remark);
    }
}
